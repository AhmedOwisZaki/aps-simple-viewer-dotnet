using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Autodesk.Forge.DesignAutomation.Model;

[ApiController]
[Route("api/designautomation")]
[Route("api/designauto")]
public class DesignAutomationController : ControllerBase
{
    private readonly APS _aps;

    public DesignAutomationController(APS aps)
    {
        _aps = aps;
    }

    [HttpPost("insert-dxf")]
    public async Task<ActionResult> InsertDxf([FromForm] string urn, [FromForm] IFormFile dxfFile)
    {
        try
        {
            if (dxfFile == null) return BadRequest("DXF file is missing.");
            if (string.IsNullOrEmpty(urn)) return BadRequest("Select a Revit model first.");

            // 1. Prepare Keys
            var objectId = Base64Decode(urn);
            var rvtKey = objectId.Split('/').Last();
            var dxfKey = $"input-{Guid.NewGuid()}-{dxfFile.FileName}";
            var outputKey = $"result-{Guid.NewGuid()}-{rvtKey}";

            // 2. Upload DXF
            using (var stream = dxfFile.OpenReadStream())
            {
                await _aps.UploadModel(dxfKey, stream);
            }

            // 3. Create Signed URLs
            var rvtUrl = await _aps.CreateSignedUrl(rvtKey, Autodesk.Oss.Model.Access.Read);
            var dxfUrl = await _aps.CreateSignedUrl(dxfKey, Autodesk.Oss.Model.Access.Read);
            var outputUrl = await _aps.CreateSignedUrl(outputKey, Autodesk.Oss.Model.Access.ReadWrite);

            // 4. Submit WorkItem
            var status = await _aps.CreateWorkItem(rvtUrl, dxfUrl, outputUrl);
            Console.WriteLine($"[DESIGN AUTOMATION] WorkItem submitted: {status.Id} (Status: {status.Status})");

            return Ok(new { workItemId = status.Id, outputKey = outputKey });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DESIGN AUTOMATION ERROR] {ex.Message}");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("status/{id}")]
    public async Task<ActionResult> GetStatus(string id)
    {
        try
        {
            var status = await _aps.GetWorkItemStatus(id);
            return Ok(status);
        }
        catch (Exception ex)
        {
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPost("new-revit-from-dxf")]
    public async Task<ActionResult> NewRevitFromDxf([FromForm] IFormFile dxfFile, [FromForm] string newName, [FromForm] string baseModelUrn)
    {
        try
        {
            if (dxfFile == null)
            {
                return BadRequest("DXF file is missing.");
            }

            if (string.IsNullOrEmpty(baseModelUrn))
            {
                return BadRequest("Base model URN is required.");
            }

            // Decode the base model URN to get the object key
            var baseObjectId = Base64Decode(baseModelUrn);
            var baseObjectKey = baseObjectId.Split('/').Last();

            // Determine target name
            string targetObjectKey;
            if (!string.IsNullOrWhiteSpace(newName))
            {
                targetObjectKey = newName.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase) ? newName : newName + ".rvt";
            }
            else
            {
                targetObjectKey = $"copy-{Guid.NewGuid()}-{baseObjectKey}";
            }

            // Copy the base model to create the new file
            var copiedModel = await _aps.CopyModel(baseObjectKey, targetObjectKey);

            // Upload DXF
            string dxfKey = $"input-{Guid.NewGuid()}-{dxfFile.FileName}";
            using (var stream = dxfFile.OpenReadStream())
            {
                await _aps.UploadModel(dxfKey, stream);
            }

            // Create Signed URLs for Design Automation
            var rvtUrl = await _aps.CreateSignedUrl(targetObjectKey, Autodesk.Oss.Model.Access.ReadWrite);
            var dxfUrl = await _aps.CreateSignedUrl(dxfKey, Autodesk.Oss.Model.Access.Read);
            var outputUrl = rvtUrl; // Overwrite the copied file

            // Submit WorkItem to insert DXF into the new model
            var status = await _aps.CreateWorkItem(rvtUrl, dxfUrl, outputUrl);
            Console.WriteLine($"[DESIGN AUTOMATION] WorkItem submitted: {status.Id} (Status: {status.Status})");

            return Ok(new { 
                workItemId = status.Id,
                outputKey = targetObjectKey,
                message = $"Creating new model '{targetObjectKey}' with DXF inserted..."
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[NEW REVIT FROM DXF ERROR] {ex.Message}");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPost("redeploy")]
    public async Task<ActionResult> Redeploy()
    {
        try
        {
            var packagePath = Path.Combine(Directory.GetCurrentDirectory(), "DesignAutomation", "LinkDxfApp.bundle");
            var result = await _aps.DeployAppBundle(packagePath);
            return Ok(new { message = result });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[REDEPLOY ERROR] {ex.Message}");
            return StatusCode(500, ex.Message);
        }
    }

    private static string Base64Decode(string input)
    {
        var output = input.Replace('-', '+').Replace('_', '/');
        switch (output.Length % 4)
        {
            case 2: output += "=="; break;
            case 3: output += "="; break;
        }
        var bytes = System.Convert.FromBase64String(output);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }
}
