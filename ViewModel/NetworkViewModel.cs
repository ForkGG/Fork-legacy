using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Fork.Logic.Controller;
using Fork.Logic.Logging;
using Fork.Logic.Manager;
using Fork.Logic.Model.ProxyModels;
using Fork.Logic.Persistence;
using ServerVersion = Fork.Logic.Model.ServerVersion;
using Fork.Logic.Model.ServerConsole;
using Fork.Logic.Model.Settings;
using Fork.View.Xaml2.Pages.Network;
using Fork.View.Xaml2.Pages.Server;
using Fork.View.Xaml2.Pages.Settings;
using GongSolutions.Wpf.DragDrop;
using ConsolePage = Fork.View.Xaml2.Pages.Network.ConsolePage;
using Group = Fork.Logic.Model.ProxyModels.Group;

namespace Fork.ViewModel;

public class NetworkViewModel : EntityViewModel
{
    public NetworkViewModel(Network network) : base(network)
    {
        if (Network == null)
        {
            throw new Exception();
        }

        DateTime start = DateTime.Now;
        Console.WriteLine("Starting initialization of ViewModel for Network " + Network.Name);
        TimeSpan t = DateTime.Now - start;
        ReadSettings();
        UpdateAddressInfo();
        Application.Current.Dispatcher.Invoke(new Action(() => EntityPage = new NetworkPage(this)));
        Application.Current.Dispatcher.Invoke(new Action(() => ConsolePage = new ConsolePage(this)));
        Application.Current.Dispatcher.Invoke(
            new Action(() => PluginsPage = new PluginsPage(new PluginViewModel(this))));
        Application.Current.Dispatcher.Invoke(new Action(() => SettingsViewModel = new SettingsViewModel(this)));

        DropHandler = new ServerDropHandler(this);

        if (!ApplicationManager.Initialized)
        {
            ApplicationManager.ApplicationInitialized += () =>
            {
                Application.Current.Dispatcher?.Invoke(StartSettingsReader);
                LoadVelocityServers();
            };
        }
        else
        {
            Application.Current.Dispatcher?.Invoke(StartSettingsReader);
            LoadVelocityServers();
        }

        Console.WriteLine("Server ViewModel for " + Network.Name + " initialized in " + t.Seconds + "." +
                          t.Milliseconds + "s");
    }

    public Network Network => Entity as Network;

    public ObservableCollection<NetworkServer> Servers { get; set; } = new();
    public ObservableCollection<Permission> Permissions { get; set; } = new();
    public ObservableCollection<Group> Groups { get; set; } = new();

    public string NetworkTitle => Name + " - " + Network.Version.Type;

    public ServerDropHandler DropHandler { get; private set; }

    public void RemoveServer(NetworkServer networkServer)
    {
        if (networkServer == null || !Servers.Contains(networkServer)) return;

        Application.Current.Dispatcher?.Invoke(() => Servers.Remove(networkServer));

        if (Network.ProxyType == ServerVersion.VersionType.Velocity)
            SaveVelocityServers();
        else
            SaveSettings();
    }

    public void AddServer(ServerViewModel serverViewModel, int index)
    {
        if (Network.ProxyType == ServerVersion.VersionType.Velocity)
        {
            AddToConsole(new ConsoleMessage(
                "Velocity manages backend servers in velocity.toml — use the Settings editor to configure them.",
                ConsoleMessage.MessageLevel.WARN));
            return;
        }

        string uid = serverViewModel.Server.UID;
        Server server = new()
        {
            address = "0.0.0.0:" + serverViewModel.Server.ServerSettings.ServerPort,
            ForkServer = true,
            ForkServerUid = uid,
            motd = serverViewModel.Server.ServerSettings.Motd,
            restricted = false
        };
        NetworkForkServer networkForkServer = new(serverViewModel, server, serverViewModel.Server.Name);

        bool contains = false;
        foreach (NetworkServer networkServer in Servers)
            if (networkServer is NetworkForkServer ForkServer)
            {
                if (ForkServer.ServerViewModel.Server.UID.Equals(uid))
                {
                    contains = true;
                }
            }

        if (!contains)
        {
            string pattern = $"^{networkForkServer.Name}(?<match>[0-9]+)?$";
            Regex regex = new(pattern);

            long lastlyAdded = 0;
            bool rename = false;
            Collection<string> toRemove = new();
            foreach (string storedName in Network.Config.servers.Keys)
            {
                Server net = Network.Config.servers[storedName];
                if (net.address == networkForkServer.Address)
                {
                    if (net.ForkServer)
                    {
                        AddToConsole(new ConsoleMessage(
                            $"Refused to add server {networkForkServer.Name} because it's already on the network",
                            ConsoleMessage.MessageLevel.ERROR));
                        return;
                    }

                    toRemove.Add(storedName);
                    break;
                }

                Match match = regex.Match(storedName);
                if (match.Success)
                {
                    string num = match.Groups["match"].Value;
                    if (num != null && num.Trim().Length > 0)
                    {
                        long value = long.Parse(num);
                        if (value > lastlyAdded)
                        {
                            lastlyAdded = value;
                        }
                    }

                    rename = true;
                }
            }

            if (toRemove.Count > 0)
            {
                foreach (string net in toRemove)
                    try
                    {
                        Network.Config.servers.Remove(net);
                        NetworkServer sv = null;
                        foreach (NetworkServer networkServer in Servers)
                            if (networkServer.Name.Equals(net))
                            {
                                sv = networkServer;
                                break;
                            }

                        if (sv != null)
                        {
                            RemoveServer(sv);
                        }

                        AddToConsole(new ConsoleMessage(
                            $"Removing non-fork server {net} because a Fork server with the same information has been added",
                            ConsoleMessage.MessageLevel.WARN));
                    }
                    catch (KeyNotFoundException)
                    {
                    }
            }

            if (rename)
            {
                string newName = $"{networkForkServer.Name}{lastlyAdded + 1}";
                networkForkServer.Name = newName;
            }

            Application.Current.Dispatcher?.Invoke(() =>
            {
                try
                {
                    Servers.Insert(index, networkForkServer);
                }
                catch (ArgumentOutOfRangeException)
                {
                    Servers.Add(networkForkServer);
                }
            });
            SaveSettings();
        }
    }

    public void AddServer(Server server, string name)
    {
        if (Network.ProxyType == ServerVersion.VersionType.Velocity) return;

        NetworkExternalServer networkExternalServer = new(server, name);
        if (!Network.Config.servers.ContainsKey(name))
        {
            Application.Current.Dispatcher?.Invoke(() => Servers.Add(networkExternalServer));
            SaveSettings();
        }
    }

    /// <summary>
    ///     Auto-configures velocity.toml, server.properties, and paper-global.yml so the given
    ///     server joins the Velocity network with MODERN forwarding.
    /// </summary>
    public async Task AddVelocityServerAsync(ServerViewModel serverViewModel)
    {
        string velocityDir = Path.Combine(App.ServerPath, Network.Name);
        string serverDir = Path.Combine(App.ServerPath, serverViewModel.Server.Name);
        string address = "127.0.0.1:" + serverViewModel.Server.ServerSettings.ServerPort;

        // Deduplicate TOML key if a server with the same base name already exists
        string baseName = serverViewModel.Server.Name.ToLower().Replace(" ", "_");
        string serverName = baseName;
        int counter = 2;
        while (Servers.Any(s => s.Name == serverName))
            serverName = $"{baseName}{counter++}";

        // Check duplicate by address (same server already connected)
        if (Servers.Any(s => s.Address == address))
        {
            AddToConsole(new ConsoleMessage(
                $"Server {serverViewModel.Server.Name} is already connected to this Velocity network.",
                ConsoleMessage.MessageLevel.ERROR));
            return;
        }

        string secret = VelocityConfigEditor.GetOrCreateForwardingSecret(velocityDir);

        // Add to in-memory Servers first so SaveVelocityServers picks it up
        Server serverConfig = new()
        {
            address = address, ForkServer = true,
            ForkServerUid = serverViewModel.Server.UID,
            motd = serverViewModel.Server.ServerSettings.Motd,
            restricted = false
        };
        NetworkForkServer entry = new(serverViewModel, serverConfig, serverName);
        Application.Current.Dispatcher?.Invoke(() => Servers.Add(entry));

        // velocity.toml: rebuild servers section + ensure MODERN forwarding mode
        string tomlPath = Path.Combine(velocityDir, "velocity.toml");
        if (File.Exists(tomlPath))
        {
            string toml = File.ReadAllText(tomlPath);
            toml = VelocityConfigEditor.SetForwardingMode(toml, "MODERN");
            toml = VelocityConfigEditor.SetServers(toml, Servers.Select(s => (s.Name, s.Address)));
            File.WriteAllText(tomlPath, toml);
            AddToConsole(new ConsoleMessage($"velocity.toml: added \"{serverName}\" = \"{address}\"",
                ConsoleMessage.MessageLevel.INFO));
        }
        else
        {
            AddToConsole(new ConsoleMessage(
                "WARNING: velocity.toml not found. Start Velocity once to generate it, then add this server again.",
                ConsoleMessage.MessageLevel.WARN));
        }

        // server.properties: online-mode = false
        var props = new FileReader().ReadServerSettings(serverDir);
        if (props != null)
        {
            props["online-mode"] = "false";
            await new FileWriter().WriteServerSettings(serverDir, props);
            AddToConsole(new ConsoleMessage(
                $"{serverViewModel.Server.Name}/server.properties: set online-mode=false",
                ConsoleMessage.MessageLevel.INFO));
        }

        // config/paper-global.yml: enable velocity forwarding
        string paperGlobalPath = Path.Combine(serverDir, "config", "paper-global.yml");
        if (File.Exists(paperGlobalPath))
        {
            string yaml = File.ReadAllText(paperGlobalPath);
            yaml = VelocityConfigEditor.ApplyVelocityForwarding(yaml, secret);
            File.WriteAllText(paperGlobalPath, yaml);
            AddToConsole(new ConsoleMessage(
                $"{serverViewModel.Server.Name}/config/paper-global.yml: enabled Velocity MODERN forwarding",
                ConsoleMessage.MessageLevel.INFO));
        }
        else
        {
            AddToConsole(new ConsoleMessage(
                $"WARNING: {serverViewModel.Server.Name}/config/paper-global.yml not found. " +
                "Start the server once to generate it, then re-add it to Velocity.",
                ConsoleMessage.MessageLevel.WARN));
        }
    }

    /// <summary>
    ///     Rewrites the [servers] section and try list in velocity.toml from the current in-memory
    ///     Servers collection. Call after any rename or reorder.
    /// </summary>
    public void SaveVelocityServers()
    {
        if (Network.ProxyType != ServerVersion.VersionType.Velocity) return;
        string tomlPath = Path.Combine(App.ServerPath, Network.Name, "velocity.toml");
        if (!File.Exists(tomlPath)) return;

        string toml = File.ReadAllText(tomlPath);
        toml = VelocityConfigEditor.SetServers(toml, Servers.Select(s => (s.Name, s.Address)));
        File.WriteAllText(tomlPath, toml);
    }

    /// <summary>
    ///     Loads backend servers from velocity.toml into the Servers collection (matched by port to Fork servers).
    /// </summary>
    public void LoadVelocityServers()
    {
        if (Network.ProxyType != ServerVersion.VersionType.Velocity) return;

        new Thread(() =>
        {
            while (!ServerManager.Initialized) Thread.Sleep(500);

            string tomlPath = Path.Combine(App.ServerPath, Network.Name, "velocity.toml");
            if (!File.Exists(tomlPath)) return;

            string toml = File.ReadAllText(tomlPath);
            var entries = VelocityConfigEditor.GetServers(toml);

            var servers = new List<NetworkServer>();
            foreach (var (name, addr) in entries)
            {
                string port = addr.Contains(':') ? addr.Split(':')[^1] : "";
                EntityViewModel match = null;
                foreach (EntityViewModel e in ServerManager.Instance.Entities)
                    if (e is ServerViewModel sv && sv.Server.ServerSettings.ServerPort.ToString() == port)
                    { match = e; break; }

                if (match is ServerViewModel svm)
                {
                    Server cfg = new() { address = addr, ForkServer = true, ForkServerUid = svm.Server.UID, motd = "", restricted = false };
                    servers.Add(new NetworkForkServer(svm, cfg, name));
                }
                else
                {
                    Server cfg = new() { address = addr, ForkServer = false, restricted = false, motd = "" };
                    servers.Add(new NetworkExternalServer(cfg, name));
                }
            }

            Application.Current.Dispatcher?.Invoke(() => Servers = new ObservableCollection<NetworkServer>(servers));
        }).Start();
    }

    public void RemovePermission(Permission permission)
    {
        if (Permissions.Contains(permission))
        {
            Application.Current.Dispatcher?.Invoke(() => Permissions.Remove(permission));
            SaveSettings();
        }
    }

    public void AddPermission(Permission permission)
    {
        foreach (Permission p in Permissions)
            if (p.Name.Equals(permission.Name))
            {
                return;
            }

        Application.Current.Dispatcher?.Invoke(() => Permissions.Add(permission));
        SaveSettings();
    }

    public void RemoveGroup(Group group)
    {
        if (Groups.Contains(group))
        {
            Application.Current.Dispatcher?.Invoke(() => Groups.Remove(group));
            SaveSettings();
        }
    }

    public void AddGroup(Group group)
    {
        foreach (Group g in Groups)
            if (g.User.Equals(group.User))
            {
                return;
            }

        Application.Current.Dispatcher?.Invoke(() => Groups.Add(group));
        SaveSettings();
    }

    public void ReadSettings()
    {
        if (Network.ProxyType == ServerVersion.VersionType.Velocity) return;

        Network.ReadSettings();
        new Thread(() =>
        {
            LoadGroupsFromConfig(Network.Config);
            LoadPermissionsFromConfig(Network.Config);
            LoadServersFromConfig(Network.Config);
        }).Start();
    }

    public void SaveConfig()
    {
        if (Network.ProxyType == ServerVersion.VersionType.Velocity) return;

        new Thread(() =>
        {
            StoreServersToConfig(Network.Config);
            StorePermissionsToConfig(Network.Config);
            StoreGroupsToConfig(Network.Config);
            Network.WriteSettings();
            UpdateAddressInfo();
        }).Start();
    }

    public void UpdateServer(NetworkServer networkServer, ServerViewModel serverViewModel)
    {
        if (Servers.Contains(networkServer)
            && networkServer is NetworkForkServer networkForkServer
            && networkForkServer.ServerViewModel == serverViewModel)
        {
            networkServer.Address = "0.0.0.0:" + serverViewModel.Server.ServerSettings.ServerPort;
            networkServer.Motd = serverViewModel.Server.ServerSettings.Motd;
            SaveConfig();
            //Update UI
            foreach (ISettingsPage page in SettingsViewModel.SettingsPages)
                if (page is ProxySettingsPage settingsPage)
                {
                    Application.Current.Dispatcher?.Invoke(() => settingsPage.Reload());
                }
        }
    }

    private void UpdateAddressInfo()
    {
        if (Network.ProxyType == ServerVersion.VersionType.Velocity) return;
        AddressInfo = new APIController().GetExternalIPAddress() + ":" + Network.Port;
    }

    private void LoadServersFromConfig(BungeeSettings settings)
    {
        while (!ServerManager.Initialized) Thread.Sleep(500);

        List<NetworkServer> servers = new();
        if (settings.servers == null)
        {
            Servers = new ObservableCollection<NetworkServer>();
            return;
        }

        foreach (KeyValuePair<string, Server> settingsServer in settings.servers)
        {
            string name = settingsServer.Key;
            if (settingsServer.Value.ForkServer)
            {
                EntityViewModel viewModel =
                    ServerManager.Instance.GetEntityViewModelByUid(settingsServer.Value.ForkServerUid);
                if (viewModel is ServerViewModel serverViewModel)
                {
                    NetworkForkServer server = new(serverViewModel, settingsServer.Value, name);
                    servers.Add(server);
                }
                else
                {
                    Console.WriteLine("[FATAL] Error finding server with UID " +
                                      settingsServer.Value.ForkServerUid + " for network " + Network.Name);
                    ErrorLogger.Append(new Exception("[FATAL] Error finding server with UID " +
                                                     settingsServer.Value.ForkServerUid + " for network " +
                                                     Network.Name));
                }
            }
            else
            {
                NetworkExternalServer server = new(settingsServer.Value, name);
                servers.Add(server);
            }
        }

        Servers = new ObservableCollection<NetworkServer>(servers);
    }

    private void StoreServersToConfig(BungeeSettings settings)
    {
        settings.servers = new Dictionary<string, Server>();
        foreach (NetworkServer networkServer in Servers)
            try
            {
                settings.servers.Add(networkServer.Name, networkServer.ProxyServer);
            }
            catch (ArgumentException)
            {
            }

        if (settings.listeners.Count < 1)
        {
            settings.listeners.Add(new Listener());
        }

        settings.listeners[0].priorities = new List<string>();
        foreach (NetworkServer server in Servers) settings.listeners[0].priorities.Add(server.Name);
    }

    private void LoadPermissionsFromConfig(BungeeSettings settings)
    {
        while (!ServerManager.Initialized) Thread.Sleep(500);

        List<Permission> permissions = new();
        if (settings.permissions == null)
        {
            Permissions = new ObservableCollection<Permission>();
            return;
        }

        foreach (KeyValuePair<string, List<string>> keyValuePair in settings.permissions)
        {
            Permission p = new(keyValuePair.Key, new ObservableCollection<string>(keyValuePair.Value));
            permissions.Add(p);
        }

        Permissions = new ObservableCollection<Permission>(permissions);
    }

    private void StorePermissionsToConfig(BungeeSettings settings)
    {
        settings.permissions = new Dictionary<string, List<string>>();
        foreach (Permission permission in Permissions)
            settings.permissions.Add(permission.Name, new List<string>(permission.PermissionList));
    }

    private void LoadGroupsFromConfig(BungeeSettings settings)
    {
        while (!ServerManager.Initialized) Thread.Sleep(500);

        List<Group> groups = new();
        if (settings.groups == null)
        {
            Groups = new ObservableCollection<Group>();
            return;
        }

        foreach (KeyValuePair<string, List<string>> keyValuePair in settings.groups)
        {
            Group g = new(keyValuePair.Key, new ObservableCollection<string>(keyValuePair.Value));
            groups.Add(g);
        }

        Groups = new ObservableCollection<Group>(groups);
    }

    private void StoreGroupsToConfig(BungeeSettings settings)
    {
        settings.groups = new Dictionary<string, List<string>>();
        foreach (Group group in Groups) settings.groups.Add(group.User, new List<string>(group.Groups));
    }

    public class ServerDropHandler : IDropTarget
    {
        private readonly DefaultDropHandler dropHandler = new();
        private readonly NetworkViewModel networkViewModel;

        public ServerDropHandler(NetworkViewModel viewModel)
        {
            networkViewModel = viewModel;
        }

        public void DragOver(IDropInfo dropInfo)
        {
            if (dropInfo.Data is NetworkServer && dropInfo.TargetItem is NetworkServer)
            {
                dropHandler.DragOver(dropInfo);
            }
            else if (dropInfo.Data is ServerViewModel)
            {
                dropInfo.DropTargetAdorner = DropTargetAdorners.Insert;
                dropInfo.Effects = DragDropEffects.Copy;
            }
        }

        public void Drop(IDropInfo dropInfo)
        {
            if (dropInfo.Data is ServerViewModel serverViewModel)
            {
                networkViewModel.AddServer(serverViewModel, dropInfo.InsertIndex);
            }

            if (dropInfo.Data is NetworkServer)
            {
                dropHandler.Drop(dropInfo);
            }
        }
    }
}