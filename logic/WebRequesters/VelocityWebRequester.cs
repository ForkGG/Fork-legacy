using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Fork.Logic.Logging;
using Fork.Logic.Manager;
using Fork.Logic.Model;
using Newtonsoft.Json;

namespace Fork.Logic.WebRequesters;

public class VelocityWebRequester
{
    public async Task<ServerVersion> RequestLatestVelocityVersion()
    {
        string url = "https://api.papermc.io/v2/projects/velocity";
        string json = ResponseCache.Instance.UncacheResponse(url);
        if (json == null)
        {
            try
            {
                Uri uri = new(url);
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
                request.UserAgent = ApplicationManager.UserAgent;
                using (WebResponse response = request.GetResponse())
                using (Stream stream = response.GetResponseStream())
                using (StreamReader reader = new(stream))
                    json = await reader.ReadToEndAsync();

                ResponseCache.Instance.CacheResponse(url, json);
            }
            catch (WebException e)
            {
                ErrorLogger.Append(e);
                Console.WriteLine(
                    "WebException while requesting latest Velocity version (Either papermc.io is down or your internet connection is not working)");
                return null;
            }
        }

        VelocityVersions velocityVersions = JsonConvert.DeserializeObject<VelocityVersions>(json);
        if (velocityVersions == null || !velocityVersions.project_id.Equals("velocity"))
        {
            return null;
        }

        string version = velocityVersions.versions.Reverse().FirstOrDefault();
        int build = await RequestLatestBuildId(version);
        ServerVersion velocityVersion = new();
        velocityVersion.Type = ServerVersion.VersionType.Velocity;
        velocityVersion.Version = version;
        velocityVersion.JarLink =
            $"https://api.papermc.io/v2/projects/velocity/versions/{version}/builds/{build}/downloads/velocity-{version}-{build}.jar";

        return velocityVersion;
    }

    private async Task<int> RequestLatestBuildId(string version)
    {
        string url = "https://api.papermc.io/v2/projects/velocity/versions/" + version;
        try
        {
            HttpWebRequest request = WebRequest.CreateHttp(url);
            request.UserAgent = ApplicationManager.UserAgent;
            using WebResponse response = request.GetResponse();
            await using Stream stream = response.GetResponseStream();
            using StreamReader reader = new(stream);
            string json = await reader.ReadToEndAsync();
            VelocityVersion obj = JsonConvert.DeserializeObject<VelocityVersion>(json);
            return obj.builds.LastOrDefault();
        }
        catch (Exception e)
        {
            ErrorLogger.Append(e);
            Console.WriteLine("Could not get latest build id for velocity version " + version);
            return 0;
        }
    }

    private class VelocityVersions
    {
        public string project_id;
        public string project_name;
        public string[] version_groups;
        public string[] versions;
    }

    private class VelocityVersion
    {
        public int[] builds;
        public string project_id;
        public string project_name;
        public string version;
    }
}
