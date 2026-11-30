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
        httpClient = new HttpClient(handler ?? new SocketsHttpHandler
        {
            ConnectCallback = ModDbConnection.ConnectAsync,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All
        }) { Timeout = Timeout.InfiniteTimeSpan };
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UpdaterConstants.UserAgent);
    }

    public async Task<ModDbRelease> GetLatestReleaseAsync(ManagedMod target, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await CopyResponseAsync(target.ApiUri, null, buffer, MaxMetadataBytes, $"查询 {target.Id} 版本", cancellationToken);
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
        await using (var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await CopyResponseAsync(url, cdnOrigin, destination, MaxDownloadBytes,
                $"下载 {release.Mod.Id} {release.Version}", cancellationToken);
            destination.Flush(flushToDisk: true);
        }

        PackageInstaller.ValidatePackageZip(path, release.Mod, release.Version);
    }

    private async Task<HttpResponseMessage> GetAsync(Uri url, Uri? cdnOrigin, string operation, CancellationToken token)
    {
        for (var redirects = 0; ; redirects++)
        {
            if (!ModDbRelease.IsOfficialUri(url) &&
                !(cdnOrigin is not null && url.UserInfo.Length == 0 &&
                  url.Scheme == cdnOrigin.Scheme && url.IdnHost == cdnOrigin.IdnHost && url.Port == cdnOrigin.Port))
            {
                throw new InvalidOperationException($"更新地址不受信任：{url.Authority}");
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(timeout);
            HttpResponseMessage response;
            try
            {
                response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            }
            catch (OperationCanceledException ex) when (deadline.IsCancellationRequested && !token.IsCancellationRequested)
            {
                throw new TimeoutException($"{operation}超时（{url.Authority}，等待响应头超过 {timeout.TotalSeconds:g} 秒）。", ex);
            }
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

    private async Task CopyResponseAsync(Uri url, Uri? cdnOrigin, Stream destination, long limit, string operation, CancellationToken token)
    {
        using var response = await GetAsync(url, cdnOrigin, operation, token);
        var host = (response.RequestMessage?.RequestUri ?? url).Authority;
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("下载响应超过允许的大小限制。");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        long total = 0;
        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(deadline.Token);
            var buffer = new byte[81920];
            while (true)
            {
                var read = await source.ReadAsync(buffer, deadline.Token);
                if (read == 0) break;
                deadline.CancelAfter(timeout);
                total += read;
                if (total > limit) throw new InvalidDataException("下载响应超过允许的大小限制。");
                await destination.WriteAsync(buffer.AsMemory(0, read), deadline.Token);
            }
        }
        catch (OperationCanceledException ex) when (deadline.IsCancellationRequested && !token.IsCancellationRequested)
        {
            throw new TimeoutException($"{operation}超时（{host}，已收到 {total} 字节，连续 {timeout.TotalSeconds:g} 秒未收到数据）。", ex);
        }
    }

    public void Dispose() => httpClient.Dispose();
}
