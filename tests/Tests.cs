using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Planetarium.Nina;
using Xunit;

public class FormatTests {
    [Theory]
    [InlineData(10.6847, "00h 42m 44s")]
    [InlineData(0, "00h 00m 00s")]
    [InlineData(359.99999, "00h 00m 00s")]   // arrondi au-delà de 24 h
    [InlineData(14.9999999, "01h 00m 00s")]  // pas de « 59m 60s »
    public void Ra(double deg, string text) => Assert.Equal(text, TargetFormat.Ra(deg));

    [Theory]
    [InlineData(41.269, "+41° 16′ 08″")]
    [InlineData(-0.2867, "−00° 17′ 12″")]    // signe gardé entre 0 et −1°
    [InlineData(-7.99999, "−08° 00′ 00″")]
    [InlineData(-0.00001, "+00° 00′ 00″")]
    public void Dec(double deg, string text) => Assert.Equal(text, TargetFormat.Dec(deg));

    private static SavedTarget T(string name, string cat, bool visible = true, double? pa = null) => new(1, name, cat, visible, 1, 2, pa);

    [Fact]
    public void GroupsAndSearch() {
        var all = new[] { T("M 31", "Hiver", pa: 350), T("Cœur", "Hiver"), T("Dentelles", "Été", visible: false), T("Seule", "") };
        Assert.Equal(new[] { "Hiver", "Sans catégorie" }, TargetFormat.Group(all, "", false).Select(g => g.Name));
        Assert.Equal(3, TargetFormat.Group(all, "", true).Count);
        Assert.Equal("M 31", TargetFormat.Group(all, "m31", false).Single().Rows.Single().Target.Name);
        Assert.Equal("Dentelles", TargetFormat.Group(all, "ete", true).Single().Rows.Single().Target.Name);
        Assert.Equal("350°", TargetFormat.Angle(350));
        Assert.Equal("12,5°", TargetFormat.Angle(12.5));
        Assert.Equal("sans rotation", TargetFormat.Angle(null));
        Assert.Equal("0°", TargetFormat.Angle(0)); // un vrai 0° n'est pas « sans rotation »
    }
}

public class StoreTests : IDisposable {
    private readonly string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private LocalStore Store() => new(dir, b => b.Reverse().ToArray(), b => b.Reverse().ToArray());
    public void Dispose() { if (Directory.Exists(dir)) Directory.Delete(dir, true); }

    [Fact]
    public void KeyAndCache() {
        var s = Store();
        Assert.Null(s.ReadToken());
        Assert.Null(s.ReadTargets());
        s.SaveToken("clé-secrète");
        Assert.Equal("clé-secrète", Store().ReadToken());
        Assert.DoesNotContain("clé-secrète", Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(dir, "key.bin"))));
        s.SaveTargets(new TargetList("Testeur", new List<SavedTarget> { new(7, "M 31", "", true, 10, 41, null) }));
        Assert.Equal("M 31", Store().ReadTargets()!.Value.List.Targets.Single().Name);
        File.WriteAllText(Path.Combine(dir, "targets.json"), "{abîmé");
        Assert.Null(Store().ReadTargets());
        s.Clear();
        Assert.Null(s.ReadToken());
        Assert.Empty(Directory.GetFiles(dir));
    }
}

public class ClientTests {
    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(reply(r));
    }
    private static HttpResponseMessage Json(string s, HttpStatusCode c = HttpStatusCode.OK) => new(c) { Content = new StringContent(s, Encoding.UTF8, "application/json") };
    private static PlanetariumClient Client(Func<HttpRequestMessage, HttpResponseMessage> f) => new(new Uri("https://exemple.test"), new Fake(f));
    private static readonly Pairing P = new("code-long", "ABCD-EFGH", "/connect.html?code=ABCD-EFGH", 1, 60);

    [Fact]
    public async Task ApprovalSurvivesNetworkFailure() {
        var n = 0;
        using var c = Client(_ => ++n switch {
            1 => Json("{\"status\":\"pending\"}"),
            2 => throw new HttpRequestException("coupure"),
            _ => Json("{\"status\":\"ok\",\"token\":\"T\",\"user\":\"P\"}"),
        });
        var r = await c.WaitForApprovalAsync(P, default);
        Assert.Equal(PairingState.Accepted, r.State);
        Assert.Equal("T", r.Token);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, PairingState.Denied)]
    [InlineData(HttpStatusCode.Gone, PairingState.Expired)]
    public async Task Refused(HttpStatusCode code, PairingState state) {
        using var c = Client(_ => Json("{}", code));
        Assert.Equal(state, (await c.WaitForApprovalAsync(P, default)).State);
    }

    [Fact]
    public async Task CancelStopsWaiting() {
        using var c = Client(_ => Json("{\"status\":\"pending\"}"));
        using var cts = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => c.WaitForApprovalAsync(P, cts.Token));
    }

    [Fact]
    public async Task ForeignPageIsRefused() {
        using var c = Client(_ => Json("{\"device_code\":\"x\",\"user_code\":\"A\",\"path\":\"https://ailleurs.test/\",\"interval\":3,\"expires_in\":600}"));
        await Assert.ThrowsAsync<HttpRequestException>(() => c.StartPairingAsync("PC", default));
    }

    [Fact]
    public async Task RevokedKey() {
        using var c = Client(r => { Assert.Equal("Bearer T", r.Headers.Authorization!.ToString()); return Json("{}", HttpStatusCode.Unauthorized); });
        await Assert.ThrowsAsync<AccessRevokedException>(() => c.GetTargetsAsync("T", default));
    }

    // Avec le vrai serveur : PLANETARIUM_TEST_URL et PLANETARIUM_TEST_COOKIE (session), sinon ignoré.
    [Fact]
    public async Task RealServer() {
        var url = Environment.GetEnvironmentVariable("PLANETARIUM_TEST_URL");
        if (string.IsNullOrEmpty(url)) return;
        using var c = new PlanetariumClient(new Uri(url));
        var p = await c.StartPairingAsync("N.I.N.A. (test)", default);
        var wait = c.WaitForApprovalAsync(p, default);
        using (var site = new HttpClient(new HttpClientHandler { UseCookies = false })) {
            var q = new HttpRequestMessage(HttpMethod.Post, url + "/api/devices/pairing") { Content = new StringContent($"{{\"code\":\"{p.UserCode}\",\"allow\":true}}", Encoding.UTF8, "application/json") };
            q.Headers.Add("Cookie", Environment.GetEnvironmentVariable("PLANETARIUM_TEST_COOKIE"));
            q.Headers.Add("Origin", "https://planetarium.konzy.space");
            (await site.SendAsync(q)).EnsureSuccessStatusCode();
        }
        var token = (await wait).Token!;
        var list = await c.GetTargetsAsync(token, default);
        Assert.Equal("Testeur", list.User);
        Assert.Equal(350, list.Targets.Single(t => t.Name == "M 31 large").PositionAngle);
        Assert.Null(list.Targets.Single(t => t.Name == "Sans").PositionAngle);
        await c.RevokeAsync(token, default);
        await Assert.ThrowsAsync<AccessRevokedException>(() => c.GetTargetsAsync(token, default));
    }
}
