using System.Net;
using System.Text.Json;

namespace VscnLanguagePackUpdater;

internal sealed class ModDbReleaseClient : IDisposable
{
    private const int MaxMetadataBytes = 4 * 1024 * 1024;
    private const int MaxDownloadBytes = 128 * 1024 * 1024;
    private const int MaxRedirects = 5;
    private readonly HttpClient httpClient;
    private readonly TimeSpan timeout;

    public ModDbReleaseClient(TimeSpan timeout, HttpMessageHandler? handler = null)
    {
        this.timeout = timeout;
        httpClient = new HttpClient(handler ?? new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All
        }) { Timeout = Timeout.InfiniteTimeSpan };
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UpdaterConstants.UserAgent);
    }

    public async Task<ModDbRelease> GetLatestReleaseAsync(ManagedMod target, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        using var response = await GetAsync(target.ApiUri, null, deadline.Token);
        using var buffer = new MemoryStream();
        await CopyContentAsync(response.Content, buffer, MaxMetadataBytes, deadline.Token);
        buffer.Position = 0;
        using var json = JsonDocument.Parse(buffer);
        return ModDbRelease.SelectLatest(json.RootElement, target);
    }

    public async Task<Uri> DownloadPackageAsync(
        ModDbRelease release, Uri? cdnOrigin, string temporaryPath,
        Action<string> onCdnFailure, CancellationToken cancellationToken)
    {
        var cdnUrl = release.GetCdnDownloadUri(cdnOrigin);
        if (cdnUrl is not null && cdnUrl != release.MainFile)
        {
            try
            {
                await DownloadAndValidateAsync(cdnUrl, cdnOrigin, temporaryPath, release, cancellationToken);
                return cdnUrl;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                File.Delete(temporaryPath);
                onCdnFailure($"CDN {cdnUrl.Authority} 下载失败，将使用官方文件地址。{ex.Message}");
            }
        }

        await DownloadAndValidateAsync(release.MainFile, null, temporaryPath, release, cancellationToken);
        return release.MainFile;
    }

    private async Task DownloadAndValidateAsync(
        Uri url, Uri? cdnOrigin, string path, ModDbRelease release, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        using var response = await GetAsync(url, cdnOrigin, deadline.Token);
        await using (var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await CopyContentAsync(response.Content, destination, MaxDownloadBytes, deadline.Token);
            destination.Flush(flushToDisk: true);
        }

        PackageInstaller.ValidatePackageZip(path, release.Mod, release.Version);
    }

    private async Task<HttpResponseMessage> GetAsync(Uri url, Uri? cdnOrigin, CancellationToken cancellationToken)
    {
        for (var redirects = 0; ; redirects++)
        {
            if (!ModDbRelease.IsOfficialUri(url) &&
                !(cdnOrigin is not null && url.UserInfo.Length == 0 &&
                  url.Scheme == cdnOrigin.Scheme && url.IdnHost == cdnOrigin.IdnHost && url.Port == cdnOrigin.Port))
            {
                throw new InvalidOperationException($"更新地址不受信任：{url.Authority}");
            }

            var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.IsSuccessStatusCode) return response;
            using (response)
            {
                if ((int)response.StatusCode is < 300 or >= 400) response.EnsureSuccessStatusCode();
                if (redirects >= MaxRedirects || response.Headers.Location is null)
                {
                    throw new HttpRequestException("更新地址重定向次数过多或缺少目标地址。");
                }
                url = new Uri(url, response.Headers.Location);
            }
        }
    }

    private static async Task CopyContentAsync(HttpContent content, Stream destination, long limit, CancellationToken token)
    {
        if (content.Headers.ContentLength > limit) throw new InvalidDataException("下载响应超过允许的大小限制。");
        await using var source = await content.ReadAsStreamAsync(token);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, token)) > 0)
        {
            total += read;
            if (total > limit) throw new InvalidDataException("下载响应超过允许的大小限制。");
            await destination.WriteAsync(buffer.AsMemory(0, read), token);
        }
    }

    public void Dispose() => httpClient.Dispose();
}
