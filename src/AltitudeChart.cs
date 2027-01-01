using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Planetarium.Nina {

    /// <summary>
    /// Mini-courbe d'altitude d'une cible, du coucher au lever du Soleil : nuit astronomique en fond, horizon du profil,
    /// repère à 30° et heure actuelle. Le détail est dans l'infobulle.
    /// </summary>
    public sealed class AltitudeChart : FrameworkElement {
        private static DependencyProperty Prop<T>(string name, T? initial = default) =>
            DependencyProperty.Register(name, typeof(T), typeof(AltitudeChart),
                new FrameworkPropertyMetadata(initial, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((AltitudeChart)d).Changed(e.Property)));

        public static readonly DependencyProperty TargetProperty = Prop<SavedTarget>(nameof(Target));
        public static readonly DependencyProperty NightProperty = Prop<Night>(nameof(Night));
        public static readonly DependencyProperty ClockProperty = Prop(nameof(Clock), DateTime.MinValue);
        public static readonly DependencyProperty LineProperty = Prop<Brush>(nameof(Line));
        public static readonly DependencyProperty NowBrushProperty = Prop<Brush>(nameof(NowBrush));

        public SavedTarget? Target { get => (SavedTarget?)GetValue(TargetProperty); set => SetValue(TargetProperty, value); }
        public Night? Night { get => (Night?)GetValue(NightProperty); set => SetValue(NightProperty, value); }
        /// <summary>Heure actuelle (UTC).</summary>
        public DateTime Clock { get => (DateTime)GetValue(ClockProperty); set => SetValue(ClockProperty, value); }
        public Brush? Line { get => (Brush?)GetValue(LineProperty); set => SetValue(LineProperty, value); }
        public Brush? NowBrush { get => (Brush?)GetValue(NowBrushProperty); set => SetValue(NowBrushProperty, value); }

        private IReadOnlyList<(DateTime Time, double Altitude, double Horizon)>? curve;

        private void Changed(DependencyProperty p) {
            if (p != TargetProperty && p != NightProperty) return;
            curve = Target is { } t && Night is { } n ? n.Curve(t.RaDeg, t.DecDeg) : null;
            ToolTip = curve == null ? null : Describe(curve);
        }

        private static string Describe(IReadOnlyList<(DateTime Time, double Altitude, double Horizon)> c) {
            var max = c.MaxBy(p => p.Altitude);
            string H(DateTime utc) => utc.ToLocalTime().ToString("HH:mm");
            if (max.Altitude <= 0) return "Sous l'horizon toute la nuit";
            var visible = c.Where(p => p.Altitude > Math.Max(0, p.Horizon)).ToList();
            return $"Au plus haut cette nuit : {max.Altitude:0}° à {H(max.Time)}"
                + (visible.Count == 0 ? "\nToujours derrière ton horizon" : $"\nVisible de {H(visible[0].Time)} à {H(visible[^1].Time)}")
                + "\n(heures de ce PC)";
        }

        protected override void OnRender(DrawingContext dc) {
            double w = ActualWidth, h = ActualHeight;
            if (curve == null || Night is not { } night || Line is not { } line || w < 10 || h < 10) return;
            var span = (night.End - night.Start).TotalSeconds;
            double X(DateTime t) => (t - night.Start).TotalSeconds / span * w;
            double Y(double alt) => h - 1 - Math.Clamp(alt, 0, 90) / 90 * (h - 2);

            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // infobulle sur toute la surface
            void Faint(double opacity, Action draw) { dc.PushOpacity(opacity); draw(); dc.Pop(); }

            if (night.Dark is { } dark) Faint(0.08, () => dc.DrawRectangle(line, null, new Rect(X(dark.From), 0, Math.Max(0, X(dark.To) - X(dark.From)), h)));
            Faint(0.22, () => dc.DrawLine(new Pen(line, 1) { DashStyle = DashStyles.Dot }, new Point(0, Y(30)), new Point(w, Y(30))));
            Faint(0.18, () => dc.DrawGeometry(line, null, Area(curve.Select(p => new Point(X(p.Time), Y(p.Altitude))), h)));
            if (night.HorizonAt != null) Faint(0.35, () => dc.DrawGeometry(line, null, Area(curve.Select(p => new Point(X(p.Time), Y(p.Horizon))), h)));
            dc.DrawGeometry(null, new Pen(line, 1.5) { LineJoin = PenLineJoin.Round }, Open(curve.Select(p => new Point(X(p.Time), Y(p.Altitude)))));
            Faint(0.4, () => dc.DrawLine(new Pen(line, 1), new Point(0, h - 0.5), new Point(w, h - 0.5)));
            if (Clock >= night.Start && Clock <= night.End && NowBrush is { } now) {
                dc.DrawLine(new Pen(now, 1.5), new Point(X(Clock), 0), new Point(X(Clock), h));
            }
            dc.Pop();
        }

        private static Geometry Open(IEnumerable<Point> points) => Shape(points.ToList(), false);

        private static Geometry Area(IEnumerable<Point> points, double bottom) {
            var p = points.ToList();
            p.Insert(0, new Point(p[0].X, bottom));
            p.Add(new Point(p[^1].X, bottom));
            return Shape(p, true);
        }

        private static Geometry Shape(List<Point> p, bool filled) {
            var g = new StreamGeometry();
            using (var c = g.Open()) {
                c.BeginFigure(p[0], filled, filled);
                c.PolyLineTo(p.Skip(1).ToList(), true, true);
            }
            g.Freeze();
            return g;
        }
    }
}
