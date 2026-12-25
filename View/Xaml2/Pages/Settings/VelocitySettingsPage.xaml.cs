using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Fork.Logic.Model;
using Fork.Logic.Model.Settings;
using Fork.ViewModel;
using GongSolutions.Wpf.DragDrop;

namespace Fork.View.Xaml2.Pages.Settings;

public partial class VelocitySettingsPage : Page, ISettingsPage, IDropTarget
{
    private readonly NetworkViewModel networkViewModel;
    private ServerViewModel pendingServer;

    public VelocitySettingsPage(SettingsViewModel viewModel)
    {
        InitializeComponent();
        SettingsFile = new SettingsFile("Backend Servers");
        networkViewModel = viewModel.EntityViewModel as NetworkViewModel;
        DataContext = networkViewModel;
    }

    public SettingsFile SettingsFile { get; set; }
    public string FileName => "Backend Servers";
    public string FileExtension => "";

    public Task SaveSettings()
    {
        networkViewModel.SaveVelocityServers();
        return Task.CompletedTask;
    }

    public void Reload()
    {
        object ctx = DataContext;
        DataContext = null;
        DataContext = ctx;
    }

    // IDropTarget — called while dragging over the drop zone
    public new void DragOver(IDropInfo dropInfo)
    {
        if (dropInfo.Data is ServerViewModel)
        {
            dropInfo.DropTargetAdorner = DropTargetAdorners.Insert;
            dropInfo.Effects = DragDropEffects.Copy;
        }
    }

    // IDropTarget — called on release
    public void Drop(IDropInfo dropInfo)
    {
        if (dropInfo.Data is not ServerViewModel serverViewModel) return;

        if (serverViewModel.Server.Version.Type != ServerVersion.VersionType.Paper &&
            serverViewModel.Server.Version.Type != ServerVersion.VersionType.Purpur)
        {
            ErrorText.Text =
                $"{serverViewModel.Server.Name} runs {serverViewModel.Server.Version.Type}, which does not support " +
                "Velocity MODERN forwarding. Only Paper and Purpur servers are supported.";
            ErrorOverlay.Visibility = Visibility.Visible;
            return;
        }

        pendingServer = serverViewModel;
        ShowConfirmOverlay(serverViewModel);
    }

    private void ShowConfirmOverlay(ServerViewModel serverViewModel)
    {
        string name = serverViewModel.Server.Name;
        string safeName = name.ToLower().Replace(" ", "_");
        string port = serverViewModel.Server.ServerSettings.ServerPort.ToString();

        OverlayServerName.Text = name;
        ChangeToml.Text = $"• velocity.toml — add \"{safeName}\" = \"127.0.0.1:{port}\" to [servers]";
        ChangeForwardingMode.Text = "• velocity.toml — set player-info-forwarding-mode = \"MODERN\"";
        ChangeOnlineMode.Text = $"• {name}/server.properties — set online-mode = false";
        ChangePaperGlobal.Text = $"• {name}/config/paper-global.yml — enable Velocity MODERN forwarding";

        ConfirmOverlay.Visibility = Visibility.Visible;
    }

    private void ConfirmCancel_Click(object sender, RoutedEventArgs e)
    {
        pendingServer = null;
        ConfirmOverlay.Visibility = Visibility.Collapsed;
    }

    private async void ConfirmApply_Click(object sender, RoutedEventArgs e)
    {
        ConfirmOverlay.Visibility = Visibility.Collapsed;
        if (pendingServer == null) return;

        ServerViewModel server = pendingServer;
        pendingServer = null;
        await networkViewModel.AddVelocityServerAsync(server);
    }

    private void ErrorOk_Click(object sender, RoutedEventArgs e)
    {
        ErrorOverlay.Visibility = Visibility.Collapsed;
    }
}
