using System;
using System.Text.Json.Serialization;

namespace Planetarium.Nina {

    /// <summary>
    /// Position envoyée au site : J2000 en degrés ; PositionAngle du nord vers l'est, AngleSource « rotator » (mesuré)
    /// ou « target » (prévu pour la cible en cours) ; champ de la caméra en degrés. null = inconnu.
    /// </summary>
    public sealed record TelescopeReport(
        [property: JsonPropertyName("ra")] double Ra,
        [property: JsonPropertyName("dec")] double Dec,
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("position_angle")] double? PositionAngle,
        [property: JsonPropertyName("angle_source")] string? AngleSource,
        [property: JsonPropertyName("fov_w")] double? FovW,
        [property: JsonPropertyName("fov_h")] double? FovH,
        [property: JsonPropertyName("target")] string? Target,
        [property: JsonPropertyName("filter")] string? Filter) {

        private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(30);

        public static string StateOf(bool parked, bool slewing, bool tracking) =>
            slewing ? "slewing" : parked ? "parked" : tracking ? "tracking" : "stopped";

        /// <summary>Champ d'un côté du capteur, en degrés (focale en mm, pixels en µm).</summary>
        public static double? Field(int pixels, double pixelSize, double focalLength) {
            if (!(pixels > 0 && pixelSize > 0 && focalLength > 0)) return null;
            var f = 2 * Math.Atan(pixels * pixelSize / 1000 / 2 / focalLength) * 180 / Math.PI;
            return f is > 0 and <= 120 ? Math.Round(f, 4) : null;
        }

        public static double? Angle(double a) => double.IsFinite(a) ? Math.Round(((a % 360) + 360) % 360, 2) % 360 : null;

        public static string? Text(string? s, int max) {
            s = s?.Trim();
            return string.IsNullOrEmpty(s) ? null : s.Length <= max ? s : s[..max];
        }

        /// <summary>Envoi utile : quelque chose a changé, ou rien n'est parti depuis 30 s (le site saurait alors que N.I.N.A. s'est tu).</summary>
        public static bool ShouldSend(TelescopeReport? last, TelescopeReport now, TimeSpan sinceLast) =>
            last is null || sinceLast >= Heartbeat || (now with { Ra = last.Ra, Dec = last.Dec }) != last
            || Separation(last, now) > 10.0 / 3600; // le guidage et le dithering ne comptent pas

        private static double Separation(TelescopeReport a, TelescopeReport b) {
            var dra = Math.Abs(a.Ra - b.Ra);
            if (dra > 180) dra = 360 - dra;
            return Math.Max(Math.Abs(a.Dec - b.Dec), dra * Math.Cos(a.Dec * Math.PI / 180));
        }
    }
}
