using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Autodesk.Oss;
using Autodesk.Oss.Model;

public partial class APS
{
    private async Task EnsureBucketExists(string bucketKey)
    {
        var auth = await GetInternalToken();
        var ossClient = new OssClient();
        try
        {
            await ossClient.GetBucketDetailsAsync(bucketKey, accessToken: auth.AccessToken);
        }
        catch (OssApiException ex)
        {
            if (ex.HttpResponseMessage.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                var payload = new CreateBucketsPayload
                {
                    BucketKey = bucketKey,
                    PolicyKey = PolicyKey.Persistent
                };
                await ossClient.CreateBucketAsync(Region.US, payload, auth.AccessToken);
            }
            else
            {
                throw;
            }
        }
    }

    public async Task<ObjectDetails> UploadModel(string objectName, Stream stream)
    {
        await EnsureBucketExists(_bucket);
        var auth = await GetInternalToken();
        var ossClient = new OssClient();
        var objectDetails = await ossClient.UploadObjectAsync(_bucket, objectName, stream, accessToken: auth.AccessToken);
        return objectDetails;
    }

    public async Task<IEnumerable<ObjectDetails>> GetObjects()
    {
        await EnsureBucketExists(_bucket);
        var auth = await GetInternalToken();
        var ossClient = new OssClient();
        const int PageSize = 64;
        var results = new List<ObjectDetails>();
        var response = await ossClient.GetObjectsAsync(_bucket, PageSize, accessToken: auth.AccessToken);
        results.AddRange(response.Items);
        while (!string.IsNullOrEmpty(response.Next))
        {
            var queryParams = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(response.Next).Query);
            response = await ossClient.GetObjectsAsync(_bucket, PageSize, startAt: queryParams["startAt"], accessToken: auth.AccessToken);
            results.AddRange(response.Items);
        }
        return results;
    }

    public async Task DeleteModel(string objectKey)
    {
        var auth = await GetInternalToken();
        var ossClient = new OssClient();
        await ossClient.DeleteObjectAsync(_bucket, objectKey, accessToken: auth.AccessToken);
    }

    public async Task<ObjectDetails> CopyModel(string sourceObjectKey, string targetObjectKey)
    {
        var auth = await GetInternalToken();
        var ossClient = new OssClient();
        
        // Download the source file
        var sourceStream = await ossClient.DownloadObjectAsync(_bucket, sourceObjectKey, accessToken: auth.AccessToken);
        
        // Re-upload with new name
        var result = await ossClient.UploadObjectAsync(_bucket, targetObjectKey, sourceStream, accessToken: auth.AccessToken);
        return result;
    }

    public async Task<System.IO.Stream> DownloadModel(string objectKey)
    {
        var auth = await GetInternalToken();
        var ossClient = new OssClient();
        
        // Copy to MemoryStream to avoid premature disposal
        var memoryStream = new System.IO.MemoryStream();
        using (var sourceStream = await ossClient.DownloadObjectAsync(_bucket, objectKey, accessToken: auth.AccessToken))
        {
            // Seek to beginning in case stream was already read
            if (sourceStream.CanSeek)
            {
                sourceStream.Position = 0;
            }
            await sourceStream.CopyToAsync(memoryStream);
        }
        
        memoryStream.Position = 0;
        return memoryStream;
    }

    public async Task<string> CreateSignedUrl(string objectKey, Access access = Access.Read)
    {
        var auth = await GetInternalToken();
        var ossClient = new OssClient();
        
        var payload = new CreateSignedResource
        {
            MinutesExpiration = 60
        };
        
        var result = await ossClient.CreateSignedResourceAsync(_bucket, objectKey, payload, access, accessToken: auth.AccessToken);
        return result.SignedUrl;
    }
}
