using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using System.Linq;
using Autodesk.Forge.Core;
using Autodesk.Forge.DesignAutomation;
using Autodesk.Forge.DesignAutomation.Model;
using System.IO.Compression;
using System.Net;

public partial class APS
{
    private const string ActivityId = "RevitDXFImportActivity_v3";
    private const string AppAlias = "dev";

    private async Task<string> GetNicknameAsync()
    {
        var auth = await GetInternalToken();
        var httpClient = new HttpClient();
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var client = new DesignAutomationClient(new ForgeService(httpClient));
        return await client.GetNicknameAsync("me");
    }

    private async Task<DesignAutomationClient> GetDAClient()
    {
        var auth = await GetInternalToken();
        var httpClient = new HttpClient();
        httpClient.Timeout = TimeSpan.FromMinutes(5); // Increase timeout for long-running workitems
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var client = new DesignAutomationClient(new ForgeService(httpClient));
        return client;
    }

    public async Task<WorkItemStatus> CreateWorkItem(string rvtUrl, string dxfUrl, string outputUrl)
    {
        var client = await GetDAClient();
        var nickname = await GetNicknameAsync();
        var activityId = $"{nickname}.{ActivityId}+{AppAlias}";

        var workItem = new WorkItem
        {
            ActivityId = activityId,
            Arguments = new Dictionary<string, IArgument>
            {
                { "rvtFile", new XrefTreeArgument { Url = rvtUrl } },
                { "dxfInput", new XrefTreeArgument { Url = dxfUrl } },
                { "result", new XrefTreeArgument { Url = outputUrl, Verb = Verb.Put } }
            }
        };

        return await client.CreateWorkItemAsync(workItem);
    }

    public async Task<WorkItemStatus> GetWorkItemStatus(string id)
    {
        var client = await GetDAClient();
        var status = await client.GetWorkitemStatusAsync(id);
        Console.WriteLine($"[WORKITEM STATUS] ID: {id}, Status: {status.Status}, Progress: {status.Progress}");
        if (status.ReportUrl != null)
        {
            Console.WriteLine($"[WORKITEM STATUS] Report URL: {status.ReportUrl}");
        }
        return status;
    }

    public async Task<string> DeployAppBundle(string packagePath)
    {
        var client = await GetDAClient();
        var nickname = await GetNicknameAsync();
        var bundleId = "LinkDxfApp_v3";
        var appBundleId = $"{nickname}.{bundleId}+{AppAlias}";

        // 1. Create Zip
        string zipPath = Path.Combine(Path.GetTempPath(), $"{bundleId}.zip");
        if (File.Exists(zipPath)) File.Delete(zipPath);
        ZipFile.CreateFromDirectory(packagePath, zipPath);

        // 2. Ensure AppBundle exists
        try
        {
            var bundles = await client.GetAppBundlesAsync();
            var qualifiedId = $"{nickname}.{bundleId}";
            var exists = bundles.Data.Any(b => b.Split('+')[0].Equals(qualifiedId, StringComparison.OrdinalIgnoreCase));

            if (!exists)
            {
                Console.WriteLine($"[DESIGN AUTOMATION] Creating new AppBundle: {bundleId}");
                await client.CreateAppBundleAsync(new AppBundle
                {
                    Id = null,
                    Engine = "Autodesk.Revit+2025",
                    Description = "Link DXF to Revit"
                }, bundleId, zipPath);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DESIGN AUTOMATION] Error during AppBundle check/create: {ex.Message}");
            // Continue even if exists, to ensure version is updated
        }

        // 3. Create Version
        AppBundle newVersion = null;
        try
        {
            Console.WriteLine($"[DESIGN AUTOMATION] Creating new version for AppBundle {bundleId}...");
            newVersion = await client.CreateAppBundleVersionAsync(bundleId, new AppBundle { Id = null, Engine = "Autodesk.Revit+2025" });
            Console.WriteLine($"[DESIGN AUTOMATION] Created AppBundle Version: {newVersion.Version}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DESIGN AUTOMATION ERROR] CreateVersion: {ex.Message}");
            throw;
        }

        try
        {
            // 4. Upload
            Console.WriteLine($"[DESIGN AUTOMATION] Uploading package to {newVersion.UploadParameters.EndpointURL}...");
            using (var httpClient = new HttpClient())
            using (var stream = File.OpenRead(zipPath))
            {
                var content = new MultipartFormDataContent();
                foreach (var parameter in newVersion.UploadParameters.FormData)
                {
                    content.Add(new StringContent(parameter.Value), parameter.Key);
                }
                content.Add(new StreamContent(stream), "file");
                var response = await httpClient.PostAsync(newVersion.UploadParameters.EndpointURL, content);
                response.EnsureSuccessStatusCode();
            }

            // 5. Update Alias
            Console.WriteLine($"[DESIGN AUTOMATION] Updating AppBundle alias '{AppAlias}' for {bundleId} Version {newVersion.Version}...");
            try 
            {
                await client.ModifyAppBundleAliasAsync(bundleId, AppAlias, new AliasPatch { Version = (int)newVersion.Version });
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                await client.CreateAppBundleAliasAsync(bundleId, new Alias { Id = AppAlias, Version = (int)newVersion.Version });
            }

            // 6. Create or Update Activity
            var activity = new Activity
            {
                Id = ActivityId,
                Appbundles = new List<string> { appBundleId },
                CommandLine = new List<string> { $"$(engine.path)\\revitcoreconsole.exe /i \"$(args[rvtFile].path)\" /al \"$(appbundles[{bundleId}].path)\"" },
                Engine = "Autodesk.Revit+2025",
                Parameters = new Dictionary<string, Parameter>
                {
                    { "rvtFile", new Parameter { Verb = Verb.Get, Description = "Input Revit model" } },
                    { "dxfInput", new Parameter { Verb = Verb.Get, Description = "Input DXF file", LocalName = "dxfInput.dxf" } },
                    { "result", new Parameter { Verb = Verb.Put, Description = "Output Revit model", LocalName = "result.rvt" } }
                }
            };

            try
            {
                Console.WriteLine($"[DESIGN AUTOMATION] Creating new version for Activity {ActivityId}...");
                // Note: For versioning, Id must be null in the object
                activity.Id = null; 
                var newActivityVersion = await client.CreateActivityVersionAsync(ActivityId, activity);
                Console.WriteLine($"[DESIGN AUTOMATION] Updating Activity alias '{AppAlias}' for Version {newActivityVersion.Version}...");
                await client.ModifyActivityAliasAsync(ActivityId, AppAlias, new AliasPatch { Version = (int)newActivityVersion.Version });
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                Console.WriteLine($"[DESIGN AUTOMATION] Activity not found. Creating Activity {ActivityId}...");
                activity.Id = ActivityId;
                await client.CreateActivityAsync(activity);
                Console.WriteLine($"[DESIGN AUTOMATION] Creating Activity alias '{AppAlias}'...");
                await client.CreateActivityAliasAsync(ActivityId, new Alias { Id = AppAlias, Version = 1 });
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DESIGN AUTOMATION ERROR] {ex.GetType().Name}: {ex.Message}");
            throw;
        }

        return $"AppBundle {appBundleId} and Activity {ActivityId} redeployed.";
    }
}
