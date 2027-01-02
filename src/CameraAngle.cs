using System;
using System.Globalization;

namespace Planetarium.Nina {

    /// <summary>Angles retenus pour un profil N.I.N.A. : saisi par l'utilisateur (caméra fixe), et dernier angle connu.</summary>
    public sealed record SavedAngles(double? Manual, double? Last);

    public static class CameraAngle {

        /// <summary>
        /// Meilleur angle disponible, et sa source : « rotator » = sûr (rotateur synchronisé, ou angle saisi),
        /// « target » = prévu pour la cible en cours, null = supposé (dernier angle connu, sinon celui du cadrage).
        /// </summary>
        public static (double? Angle, string? Source) Choose(double? rotator, double? target, SavedAngles saved, double? framing) =>
            rotator is { } r ? (r, "rotator")
            : saved.Manual is { } m ? (m, "rotator")
            : target is { } t ? (t, "target")
            : (saved.Last ?? framing, null);

        /// <summary>« 185 », « -10,5 », « 12.5° ». Vide : pas d'angle saisi (Ok, null).</summary>
        public static (bool Ok, double? Angle) Parse(string? text) {
            var s = (text ?? "").Trim().TrimEnd('°').Trim().Replace(',', '.');
            if (s.Length == 0) return (true, null);
            return double.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && Math.Abs(v) <= 360
                ? (true, TelescopeReport.Angle(v)) : (false, null);
        }

        public static string Format(double? angle) => angle?.ToString("0.##", CultureInfo.CurrentCulture) ?? "";
    }
}
