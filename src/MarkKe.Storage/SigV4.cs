using System.Security.Cryptography;
using System.Text;

namespace MarkKe.Storage;

/// <summary>AWS 簽章 v4（S3 與 Cloudflare R2 通用）。獨立成靜態類別，方便用官方範例向量驗證。</summary>
public static class SigV4
{
    public static string Hex(byte[] data) => Convert.ToHexString(data).ToLowerInvariant();
    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    /// <param name="headers">要簽名的標頭（小寫名稱，已排序）。必須含 host、x-amz-content-sha256、x-amz-date。</param>
    public static string Authorization(string method, string canonicalUri, SortedDictionary<string, string> headers, string payloadHash,
        string accessKey, string secretKey, string region, string service, DateTime utcNow)
    {
        var amzDate = utcNow.ToString("yyyyMMdd'T'HHmmss'Z'");
        var date = utcNow.ToString("yyyyMMdd");
        var canonicalHeaders = string.Concat(headers.Select(h => $"{h.Key}:{h.Value.Trim()}\n"));
        var signed = string.Join(';', headers.Keys);
        var canonicalRequest = $"{method}\n{canonicalUri}\n\n{canonicalHeaders}\n{signed}\n{payloadHash}";
        var scope = $"{date}/{region}/{service}/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)))}";
        var k = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), date), region), service), "aws4_request");
        return $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope}, SignedHeaders={signed}, Signature={Hex(Hmac(k, stringToSign))}";
    }
}
