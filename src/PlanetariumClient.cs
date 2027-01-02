using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Planetarium.Nina {

    /// <summary>Cible enregistrée. Coordonnées J2000 en degrés ; PositionAngle : angle du cadre, du nord vers l'est (null = aucun).</summary>
    public sealed record SavedTarget(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("category")] string? Category,
        [property: JsonPropertyName("visible")] bool Visible,
        [property: JsonPropertyName("ra_deg")] double RaDeg,
        [property: JsonPropertyName("dec_deg")] double DecDeg,
        [property: JsonPropertyName("position_angle")] double? PositionAngle);

    public sealed record TargetList(
        [property: JsonPropertyName("user")] string? User,
        [property: JsonPropertyName("targets")] List<SavedTarget> Targets);

    public sealed record Pairing(
        [property: JsonPropertyName("device_code")] string DeviceCode,
        [property: JsonPropertyName("user_code")] string UserCode,
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("interval")] int Interval,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    public enum PairingState { Pending, Accepted, Denied, Expired }

    public sealed record PairingResult(PairingState State, string? Token = null);

    /// <summary>La clé a été retirée depuis le site.</summary>
    public sealed class AccessRevokedException : Exception {
        public AccessRevokedException() : base("Accès retiré depuis le site.") { }
    }

    /// <summary>Échanges avec le site. Aucune dépendance à N.I.N.A. ni à Windows (testé à part, voir tests/).</summary>
    public sealed class PlanetariumClient : IDisposable {
        private readonly HttpClient http;

        public PlanetariumClient(Uri site, HttpMessageHandler? handler = null) {
            Site = site;
            // Pas de redirection suivie : la clé ne doit partir que vers le site.
            http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) {
                BaseAddress = site, Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 8 * 1024 * 1024,
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("planetarium-nina/1.2.1");
        }

        public Uri Site { get; }

        public async Task<Pairing> StartPairingAsync(string deviceName, CancellationToken ct) {
            using var r = await http.PostAsJsonAsync("/api/plugin/pair", new { name = Shorten(deviceName, 60) }, ct).ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
            var p = await r.Content.ReadFromJsonAsync<Pairing>(ct).ConfigureAwait(false);
            if (p is null || string.IsNullOrEmpty(p.DeviceCode) || !p.Path.StartsWith("/connect.html?code=", StringComparison.Ordinal)) {
                throw new HttpRequestException("Réponse inattendue du site.");
            }
            return p;
        }

        /// <summary>Attend la réponse donnée dans le navigateur. Une coupure réseau ne met pas fin à l'attente.</summary>
        public async Task<PairingResult> WaitForApprovalAsync(Pairing pairing, CancellationToken ct) {
            var pause = TimeSpan.FromSeconds(Math.Clamp(pairing.Interval, 1, 30));
            var end = DateTime.UtcNow.AddSeconds(Math.Clamp(pairing.ExpiresIn, 30, 3600));
            while (DateTime.UtcNow < end) {
                await Task.Delay(pause, ct).ConfigureAwait(false);
                try {
                    var r = await PollAsync(pairing.DeviceCode, ct).ConfigureAwait(false);
                    if (r.State != PairingState.Pending) return r;
                } catch (Exception e) when (IsNetworkError(e, ct)) { /* on réessaie */ }
            }
            return new PairingResult(PairingState.Expired);
        }

        private async Task<PairingResult> PollAsync(string deviceCode, CancellationToken ct) {
            using var r = await http.PostAsJsonAsync("/api/plugin/token", new { device_code = deviceCode }, ct).ConfigureAwait(false);
            if (r.StatusCode == HttpStatusCode.Forbidden) return new PairingResult(PairingState.Denied);
            if (r.StatusCode == HttpStatusCode.Gone) return new PairingResult(PairingState.Expired);
            r.EnsureSuccessStatusCode();
            var t = await r.Content.ReadFromJsonAsync<TokenReply>(ct).ConfigureAwait(false);
            return t?.Status == "ok" && !string.IsNullOrEmpty(t.Token)
                ? new PairingResult(PairingState.Accepted, t.Token) : new PairingResult(PairingState.Pending);
        }

        public async Task<TargetList> GetTargetsAsync(string token, CancellationToken ct) {
            using var q = Authorized(HttpMethod.Get, "/api/plugin/targets", token);
            using var r = await http.SendAsync(q, ct).ConfigureAwait(false);
            if (r.StatusCode == HttpStatusCode.Unauthorized) throw new AccessRevokedException();
            r.EnsureSuccessStatusCode();
            return await r.Content.ReadFromJsonAsync<TargetList>(ct).ConfigureAwait(false)
                ?? throw new HttpRequestException("Réponse vide du site.");
        }

        public Task SendTelescopeAsync(string token, TelescopeReport report, CancellationToken ct) =>
            TelescopeAsync(HttpMethod.Put, token, JsonContent.Create(report), ct);

        public Task ClearTelescopeAsync(string token, CancellationToken ct) => TelescopeAsync(HttpMethod.Delete, token, null, ct);

        private async Task TelescopeAsync(HttpMethod method, string token, HttpContent? body, CancellationToken ct) {
            using var q = Authorized(method, "/api/plugin/telescope", token);
            q.Content = body;
            using var r = await http.SendAsync(q, ct).ConfigureAwait(false);
            if (r.StatusCode == HttpStatusCode.Unauthorized) throw new AccessRevokedException();
            r.EnsureSuccessStatusCode();
        }

        public async Task RevokeAsync(string token, CancellationToken ct) {
            using var q = Authorized(HttpMethod.Delete, "/api/plugin/token", token);
            using var r = await http.SendAsync(q, ct).ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
        }

        /// <summary>Panne de réseau ou de site, par opposition à une annulation demandée.</summary>
        public static bool IsNetworkError(Exception e, CancellationToken ct) =>
            e is HttpRequestException or System.Text.Json.JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested);

        private static HttpRequestMessage Authorized(HttpMethod method, string path, string token) {
            var q = new HttpRequestMessage(method, path);
            q.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return q;
        }

        private static string Shorten(string s, int max) => s.Length <= max ? s : s[..max];

        public void Dispose() => http.Dispose();

        private sealed record TokenReply(
            [property: JsonPropertyName("status")] string? Status,
            [property: JsonPropertyName("token")] string? Token);
    }
}
