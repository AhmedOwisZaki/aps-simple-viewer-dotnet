using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/[controller]")]
public class ModelsController : ControllerBase
{
    public record BucketObject(string name, string urn);

    private readonly APS _aps;

    public ModelsController(APS aps)
    {
        _aps = aps;
    }

    [HttpGet()]
    public async Task<IEnumerable<BucketObject>> GetModels()
    {
        var objects = await _aps.GetObjects();
        return from o in objects
               select new BucketObject(o.ObjectKey, APS.Base64Encode(o.ObjectId));
    }

    [HttpGet("{urn}/status")]
    public async Task<TranslationStatus> GetModelStatus(string urn)
    {
        var status = await _aps.GetTranslationStatus(urn);
        return status;
    }

    public class UploadModelForm
    {
        public string Entrypoint { get; set; }

        [FromForm(Name = "model-file")]
        public IFormFile File { get; set; }
    }

    [HttpPost(), DisableRequestSizeLimit]
    public async Task<BucketObject> UploadAndTranslateModel([FromForm] UploadModelForm form)
    {
        using var stream = form.File.OpenReadStream();
        var obj = await _aps.UploadModel(form.File.FileName, stream);
        var job = await _aps.TranslateModel(obj.ObjectId, form.Entrypoint);
        return new BucketObject(obj.ObjectKey, job.Urn);
    }

    [HttpDelete("{urn}")]
    public async Task DeleteModel(string urn)
    {
        var objectId = Base64Decode(urn);
        var objectKey = objectId.Split('/').Last();
        await _aps.DeleteModel(objectKey);
    }

    [HttpGet("{urn}/download")]
    public async Task<IActionResult> GetDownloadUrl(string urn)
    {
        try
        {
            Console.WriteLine($"[DOWNLOAD] Starting download for URN: {urn}");
            
            var objectId = Base64Decode(urn);
            Console.WriteLine($"[DOWNLOAD] Decoded ObjectId: {objectId}");
            
            var objectKey = objectId.Split('/').Last();
            Console.WriteLine($"[DOWNLOAD] ObjectKey: {objectKey}");
            
            var stream = await _aps.DownloadModel(objectKey);
            Console.WriteLine($"[DOWNLOAD] Stream retrieved successfully");
            
            string fileName = Path.ChangeExtension(objectKey, ".rvt");
            Console.WriteLine($"[DOWNLOAD] Returning file: {fileName}");
            
            return File(stream, "application/octet-stream", fileName);
        }
        catch (System.Exception ex)
        {
            Console.WriteLine($"[DOWNLOAD ERROR] {ex.GetType().Name}: {ex.Message}");
            Console.WriteLine($"[DOWNLOAD ERROR] StackTrace: {ex.StackTrace}");
            return BadRequest($"Error downloading model: {ex.Message}");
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
