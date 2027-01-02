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

public class NightTests {
    private static DateTime Utc(int y, int mo, int d, int h, int mi) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    [Fact]
    public void SameAltitudeAsTheSite() { // M 31 depuis Nantes, valeurs relevées dans le planétarium
        var (alt, az) = SkyMath.Horizontal(10.6847, 41.26875, 47.2, -1.55, Utc(2027, 1, 1, 16, 27));
        Assert.InRange(alt, 71.1, 72.1);
        Assert.InRange(az, 98.9, 100.9);
    }

    [Theory]
    [InlineData(2027, 1, 1, 22, 1)]  // en pleine nuit
    [InlineData(2027, 1, 2, 3, 1)]   // après minuit : toujours la même nuit
    [InlineData(2027, 1, 1, 14, 1)]  // après-midi : la nuit qui vient
    [InlineData(2027, 1, 1, 9, 1)]   // matin, Soleil levé : la nuit qui vient
    [InlineData(2027, 1, 1, 5, 31)]  // avant l'aube : la nuit qui finit
    public void NightInNantes(int y, int mo, int d, int h, int startDay) {
        var n = Night.At(Utc(y, mo, d, h, 0), 47.2, -1.55, null);
        Assert.Equal(startDay, n.Start.Day);
        Assert.InRange(n.Start.TimeOfDay.TotalHours, 16.2, 16.6);  // coucher vers 17 h 25, heure de Paris
        Assert.InRange(n.End.TimeOfDay.TotalHours, 7.7, 8.1);      // lever vers 8 h 50
        Assert.InRange((n.Dark!.Value.To - n.Dark.Value.From).TotalHours, 11, 12.5);
    }

    [Fact]
    public void OtherPlaces() {
        // Texas : la nuit chevauche deux jours UTC.
        var t = Night.At(Utc(2027, 1, 1, 9, 0), 31.547, -99.38, null);
        Assert.InRange(t.Start, Utc(2026, 12, 31, 23, 20), Utc(2027, 1, 1, 0, 0));
        Assert.True(t.End > Utc(2027, 1, 1, 13, 0));
        // Jour polaire : 24 h affichées, pas de nuit noire. Été à Nantes : nuit sans noir complet très courte ou absente.
        var p = Night.At(Utc(2027, 6, 21, 12, 0), 78, 15, null);
        Assert.Null(p.Dark);
        Assert.Equal(24, (p.End - p.Start).TotalHours, 3);
        // Australie : pas d'erreur, et une nuit d'hiver longue.
        Assert.True((Night.At(Utc(2027, 6, 21, 12, 0), -33, 149, null) is var a ? a.End - a.Start : default).TotalHours > 13);
    }

    [Fact]
    public void CurveFollowsHorizon() {
        var c = Night.At(Utc(2027, 1, 1, 22, 0), 47.2, -1.55, az => az < 180 ? 10 : 25).Curve(10.6847, 41.269);
        Assert.Equal(97, c.Count);
        Assert.Contains(c, p => p.Horizon == 25);
        Assert.InRange(c.Max(p => p.Altitude), 83, 85);
    }
}

public class TelescopeTests {
    private static readonly TelescopeReport R = new(10.68471, 41.26875, "tracking", 350, "rotator", 1.9, 1.3, "M 31", "Ha");
    private static bool Send(TelescopeReport now, double s = 2) => TelescopeReport.ShouldSend(R, now, TimeSpan.FromSeconds(s));

    [Fact]
    public void SendsOnlyWhenUseful() {
        Assert.True(TelescopeReport.ShouldSend(null, R, TimeSpan.Zero));
        Assert.False(Send(R));
        Assert.True(Send(R, 30));                                       // signe de vie
        Assert.False(Send(R with { Dec = R.Dec + 5.0 / 3600 }));       // dithering
        Assert.True(Send(R with { Dec = R.Dec + 60.0 / 3600 }));
        Assert.True(Send(R with { State = "slewing" }));
        Assert.True(Send(R with { PositionAngle = null, AngleSource = null }));
        Assert.True(Send(R with { Filter = "OIII" }));
        // Passage par 0 h : 359,9999° et 0,0001° sont voisins.
        Assert.False(TelescopeReport.ShouldSend(R with { Ra = 359.9999 }, R with { Ra = 0.0001 }, TimeSpan.Zero));
    }

    [Fact]
    public void Values() {
        Assert.Equal(2.243, TelescopeReport.Field(6248, 3.76, 600)!.Value, 3); // APS-C, 600 mm
        Assert.Null(TelescopeReport.Field(6248, 3.76, 0));
        Assert.Null(TelescopeReport.Field(6248, double.NaN, 600));
        Assert.Equal(350, TelescopeReport.Angle(-10));
        Assert.Equal(0, TelescopeReport.Angle(359.9999));
        Assert.Null(TelescopeReport.Angle(double.NaN));
        Assert.Equal("slewing", TelescopeReport.StateOf(true, true, true));
        Assert.Equal("parked", TelescopeReport.StateOf(true, false, false));
        Assert.Null(TelescopeReport.Text("  ", 5));
        Assert.Equal("abcde", TelescopeReport.Text("abcdefg", 5));
    }

    [Fact]
    public void JsonUsesDotsAndNulls() {
        var j = System.Text.Json.JsonSerializer.Serialize(R with { PositionAngle = null, AngleSource = null });
        Assert.Contains("\"ra\":10.68471", j);
        Assert.Contains("\"position_angle\":null", j);
    }
}

public class CameraAngleTests {
    [Fact]
    public void Priority() {
        var s = new SavedAngles(20, 30);
        Assert.Equal((5, "rotator"), CameraAngle.Choose(5, 10, s, 40));
        Assert.Equal((20, "rotator"), CameraAngle.Choose(null, 10, s, 40));
        Assert.Equal((10, "target"), CameraAngle.Choose(null, 10, s with { Manual = null }, 40));
        Assert.Equal((30, null), CameraAngle.Choose(null, null, s with { Manual = null }, 40));
        Assert.Equal((40, null), CameraAngle.Choose(null, null, new SavedAngles(null, null), 40));
    }

    [Theory]
    [InlineData("", true, null)]
    [InlineData(" 185 ", true, 185.0)]
    [InlineData("-10,5", true, 349.5)]
    [InlineData("12.5°", true, 12.5)]
    [InlineData("-", false, null)]
    [InlineData("400", false, null)]
    [InlineData("abc", false, null)]
    public void Parse(string text, bool ok, double? angle) => Assert.Equal((ok, angle), CameraAngle.Parse(text));

    [Fact]
    public void KeptPerProfile() {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        new LocalStore(dir, x => x, x => x).SaveAngles(a, s => s with { Manual = 185 });
        var again = new LocalStore(dir, x => x, x => x);
        Assert.Equal(185, again.ReadAngles(a).Manual);
        Assert.Null(again.ReadAngles(b).Manual);
        Directory.Delete(dir, true);
    }
}
