using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using SaveVault.Application.Games;
using SaveVault.Infrastructure.Games.Manifests;

namespace SaveVault.Infrastructure.Tests;

public sealed class ManifestClientTests : IDisposable
{
    private const string Yaml = "Game A:\n  files:\n    <home>/a: {}\n";
    private const string NewerYaml = "Game A:\n  files:\n    <home>/a: {}\nGame B: {}\n";

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Downloads_once_and_then_asks_at_most_once_a_day_with_the_etag()
    {
        using var client = Client();
        _server.Respond(HttpStatusCode.OK, Yaml, "\"v1\"");

        Assert.Single((await client.GetAsync(refresh: false, Ct)).Games);
        _time.Advance(TimeSpan.FromHours(23));
        Assert.Single((await client.GetAsync(refresh: false, Ct)).Games);
        Assert.Single(_server.Requests);

        _time.Advance(TimeSpan.FromHours(2));
        _server.Respond(HttpStatusCode.NotModified, "", null);
        Assert.Single((await client.GetAsync(refresh: false, Ct)).Games);
        Assert.Equal(2, _server.Requests.Count);
        Assert.Equal("\"v1\"", _server.Requests[1].IfNoneMatch);
    }

    [Fact]
    public async Task Refresh_downloads_a_newer_manifest_at_once()
    {
        using var client = Client();
        _server.Respond(HttpStatusCode.OK, Yaml, "\"v1\"");
        await client.GetAsync(refresh: false, Ct);

        _server.Respond(HttpStatusCode.OK, NewerYaml, "\"v2\"");

        Assert.Equal(2, (await client.GetAsync(refresh: true, Ct)).Games.Count);
    }

    [Fact]
    public async Task Offline_the_cached_copy_is_used_and_without_one_the_manifest_is_empty()
    {
        using (var empty = Client())
        {
            _server.Fail();
            Assert.Same(Manifest.Empty, await empty.GetAsync(refresh: false, Ct));
        }

        using var client = Client();
        _server.Respond(HttpStatusCode.OK, Yaml, "\"v1\"");
        await client.GetAsync(refresh: false, Ct);
        _server.Fail();

        Assert.Single((await client.GetAsync(refresh: true, Ct)).Games);
    }

    [Fact]
    public async Task A_broken_download_never_replaces_the_good_copy()
    {
        using var client = Client();
        _server.Respond(HttpStatusCode.OK, Yaml, "\"v1\"");
        await client.GetAsync(refresh: false, Ct);

        _server.Respond(HttpStatusCode.OK, "Game: [cut off in the midd", "\"v2\"");

        Assert.Single((await client.GetAsync(refresh: true, Ct)).Games);
        Assert.Equal(Yaml, await File.ReadAllTextAsync(Path.Combine(_cache, "manifest.yaml"), Ct));
        Assert.False(File.Exists(Path.Combine(_cache, "manifest.yaml.download")));
    }

    [Fact]
    public async Task A_server_error_keeps_the_cached_copy()
    {
        using var client = Client();
        _server.Respond(HttpStatusCode.OK, Yaml, "\"v1\"");
        await client.GetAsync(refresh: false, Ct);

        _server.Respond(HttpStatusCode.InternalServerError, "", null);

        Assert.Single((await client.GetAsync(refresh: true, Ct)).Games);
    }

    private ManifestClient Client() =>
#pragma warning disable CA2000 // The handler is owned by the HttpClient, which the test disposes with the client.
        new(new HttpClient(_server), _cache, _time, NullLogger<ManifestClient>.Instance);
#pragma warning restore CA2000

    public void Dispose()
    {
        _server.Dispose();
        try
        {
            Directory.Delete(_cache, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        private Func<HttpResponseMessage> _next = () => throw new HttpRequestException("no response set");

        public List<(Uri Url, string? IfNoneMatch)> Requests { get; } = [];

        public void Respond(HttpStatusCode status, string body, string? etag) => _next = () =>
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/plain"),
            };
            if (etag is not null)
            {
                response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);
            }

            return response;
        };

        public void Fail() => _next = () => throw new HttpRequestException("offline");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!, request.Headers.IfNoneMatch.FirstOrDefault()?.ToString()));
            return Task.FromResult(_next());
        }
    }
}
