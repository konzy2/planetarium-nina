using System;
using System.Collections.Generic;

namespace Planetarium.Nina {

    /// <summary>Calculs pour les courbes d'altitude (précision de l'ordre de 0,3° : assez pour un graphique).</summary>
    public static class SkyMath {
        private const double Rad = Math.PI / 180;

        private static double DaysSinceJ2000(DateTime utc) => (utc - new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)).TotalDays;

        /// <summary>Altitude et azimut (du nord vers l'est), en degrés. Longitude positive vers l'est.</summary>
        public static (double Altitude, double Azimuth) Horizontal(double raDeg, double decDeg, double latDeg, double lonDeg, DateTime utc) {
            var sidereal = 280.46061837 + 360.98564736629 * DaysSinceJ2000(utc) + lonDeg;
            double h = (sidereal - raDeg) * Rad, d = decDeg * Rad, p = latDeg * Rad;
            var alt = Math.Asin(Math.Clamp(Math.Sin(p) * Math.Sin(d) + Math.Cos(p) * Math.Cos(d) * Math.Cos(h), -1, 1));
            var az = Math.Atan2(-Math.Cos(d) * Math.Sin(h), Math.Sin(d) * Math.Cos(p) - Math.Cos(d) * Math.Cos(h) * Math.Sin(p));
            return (alt / Rad, (az / Rad + 360) % 360);
        }

        public static double SunAltitude(double latDeg, double lonDeg, DateTime utc) {
            var n = DaysSinceJ2000(utc);
            double g = (357.528 + 0.9856003 * n) * Rad, l = 280.460 + 0.9856474 * n;
            double ecl = (l + 1.915 * Math.Sin(g) + 0.020 * Math.Sin(2 * g)) * Rad, obl = (23.439 - 0.0000004 * n) * Rad;
            var ra = Math.Atan2(Math.Cos(obl) * Math.Sin(ecl), Math.Cos(ecl)) / Rad;
            var dec = Math.Asin(Math.Sin(obl) * Math.Sin(ecl)) / Rad;
            return Horizontal(ra, dec, latDeg, lonDeg, utc).Altitude;
        }
    }

    /// <summary>
    /// La nuit en cours ou à venir, vue d'un lieu : du coucher au lever du Soleil (heures UTC).
    /// Dark : nuit astronomique (Soleil sous −18°), ou null s'il n'y en a pas.
    /// </summary>
    public sealed record Night(double Latitude, double Longitude, DateTime Start, DateTime End, (DateTime From, DateTime To)? Dark,
        Func<double, double>? HorizonAt) {

        /// <summary>Nuit à afficher à cet instant : celle en cours, sinon la prochaine.</summary>
        public static Night At(DateTime utc, double lat, double lon, Func<double, double>? horizonAt) {
            // Midi solaire précédent du lieu, puis 24 h : la nuit est au milieu, quel que soit le fuseau du PC.
            var noon = utc.Date.AddHours(12 - lon / 15);
            while (noon > utc) noon = noon.AddDays(-1);
            while (noon.AddDays(1) <= utc) noon = noon.AddDays(1);
            // Après le lever du Soleil, on montre déjà la nuit suivante.
            if (utc > noon.AddHours(12) && SkyMath.SunAltitude(lat, lon, utc) > -0.8) noon = noon.AddDays(1);

            var night = Below(noon, lat, lon, -0.8) ?? (noon, noon.AddDays(1)); // jour ou nuit polaires : 24 h
            return new Night(lat, lon, night.Item1, night.Item2, Below(noon, lat, lon, -18), horizonAt);
        }

        private static (DateTime, DateTime)? Below(DateTime noon, double lat, double lon, double limit) {
            DateTime? from = null, to = null;
            for (var m = 0; m <= 1440; m += 2) {
                var t = noon.AddMinutes(m);
                if (SkyMath.SunAltitude(lat, lon, t) >= limit) continue;
                from ??= t;
                to = t;
            }
            return from is { } a && to is { } b && b > a ? (a, b) : null;
        }

        /// <summary>Altitude d'une cible (et de l'horizon du profil dans sa direction) au fil de la nuit.</summary>
        public IReadOnlyList<(DateTime Time, double Altitude, double Horizon)> Curve(double raDeg, double decDeg, int steps = 96) {
            var points = new List<(DateTime, double, double)>(steps + 1);
            for (var i = 0; i <= steps; i++) {
                var t = Start + (End - Start) * ((double)i / steps);
                var (alt, az) = SkyMath.Horizontal(raDeg, decDeg, Latitude, Longitude, t);
                points.Add((t, alt, HorizonAt?.Invoke(az) ?? 0));
            }
            return points;
        }
    }
}
