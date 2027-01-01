using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Planetarium.Nina {

    /// <summary>Une ligne du panneau.</summary>
    public sealed record TargetRow(SavedTarget Target, string Coordinates, string Rotation);

    public sealed record TargetGroup(string Name, IReadOnlyList<TargetRow> Rows);

    /// <summary>Mise en forme, tri et recherche.</summary>
    public static class TargetFormat {

        /// <summary>Arrondi d'abord, découpé ensuite : jamais de « 60 s ».</summary>
        public static string Ra(double deg) {
            var s = (long)Math.Round(((deg % 360) + 360) % 360 / 15 * 3600) % 86400;
            return $"{s / 3600:00}h {s / 60 % 60:00}m {s % 60:00}s";
        }

        public static string Dec(double deg) {
            var s = (long)Math.Round(Math.Abs(deg) * 3600);
            return $"{(deg < 0 && s > 0 ? "−" : "+")}{s / 3600:00}° {s / 60 % 60:00}′ {s % 60:00}″";
        }

        public static string Angle(double? a) =>
            a is { } v ? $"{v.ToString("0.#", CultureInfo.GetCultureInfo("fr-FR"))}°" : "sans rotation";

        public static IReadOnlyList<TargetGroup> Group(IEnumerable<SavedTarget> targets, string? filter, bool showHidden) {
            var q = Fold(filter ?? "");
            return targets
                .Where(t => (showHidden || t.Visible) && (q.Length == 0 || Fold(t.Name).Contains(q) || Fold(t.Category ?? "").Contains(q)))
                .GroupBy(t => t.Category ?? "") // l'ordre du site est gardé
                .Select(g => new TargetGroup(g.Key.Length == 0 ? "Sans catégorie" : g.Key,
                    g.Select(t => new TargetRow(t, $"{Ra(t.RaDeg)}   {Dec(t.DecDeg)}", Angle(t.PositionAngle))).ToList()))
                .ToList();
        }

        // Recherche sans tenir compte des accents, de la casse ni des espaces : « m31 » trouve « M 31 ».
        private static string Fold(string s) {
            var b = new StringBuilder(s.Length);
            foreach (var c in s.Normalize(NormalizationForm.FormD)) {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && !char.IsWhiteSpace(c)) b.Append(char.ToLowerInvariant(c));
            }
            return b.ToString();
        }
    }
}
