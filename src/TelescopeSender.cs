using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NINA.Astrometry;
using NINA.Core.Utility;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Profile.Interfaces;
using NINA.Sequencer.Container;
using NINA.Sequencer.Interfaces.Mediator;

namespace Planetarium.Nina {

    /// <summary>Matériel et séquence, en lecture seule : aucune commande n'est envoyée.</summary>
    public sealed record Equipment(ITelescopeMediator Telescope, IRotatorMediator Rotator, ICameraMediator Camera,
        IFilterWheelMediator FilterWheel, ISequenceMediator Sequence);

    /// <summary>
    /// Envoie la position du télescope au site, si l'utilisateur l'a activé. Lit les dernières valeurs connues de N.I.N.A.
    /// toutes les 2 s, sans interroger le matériel. Une panne de réseau n'a aucun effet sur la séquence.
    /// </summary>
    public sealed class TelescopeSender {
        private static readonly TimeSpan Every = TimeSpan.FromSeconds(2), RetryAfter = TimeSpan.FromSeconds(30);

        private readonly IProfileService profiles;
        private readonly Equipment equipment;
        private readonly PlanetariumClient client;
        private readonly LocalStore store;
        private readonly Func<string?> token;      // clé si l'envoi est activé, sinon null
        private readonly Action<string> status;
        private readonly Action<string> revoked;
        private readonly Timer timer;

        private readonly SemaphoreSlim sending = new(1, 1); // un envoi à la fois
        private TelescopeReport? last;
        private string? shownWith;                 // clé avec laquelle le site affiche une position
        private DateTime lastAt, pauseUntil;
        private bool stopped;

        public TelescopeSender(IProfileService profiles, Equipment equipment, PlanetariumClient client, LocalStore store,
            Func<string?> token, Action<string> status, Action<string> revoked) {
            this.profiles = profiles;
            this.equipment = equipment;
            this.client = client;
            this.store = store;
            this.token = token;
            this.status = status;
            this.revoked = revoked;
            timer = new Timer(_ => _ = TickAsync(), null, Every, Every);
        }

        private async Task TickAsync() {
            if (stopped || DateTime.UtcNow < pauseUntil || !await sending.WaitAsync(0).ConfigureAwait(false)) return;
            string? key = null;
            try {
                key = token();
                var report = key == null ? null : Read();
                if (report == null) {
                    if (key != null) status("En attente : monture non connectée dans N.I.N.A.");
                    await WithdrawAsync(CancellationToken.None).ConfigureAwait(false);
                } else if (shownWith != key || TelescopeReport.ShouldSend(last, report, DateTime.UtcNow - lastAt)) {
                    await client.SendTelescopeAsync(key!, report, CancellationToken.None).ConfigureAwait(false);
                    last = report;
                    lastAt = DateTime.UtcNow;
                    shownWith = key;
                    if (token() == key) status($"Position envoyée à {DateTime.Now:T}");
                }
            } catch (AccessRevokedException) {
                shownWith = null;
                if (key != null) revoked(key);
            } catch (Exception e) {
                Logger.Debug($"Planetarium : position non envoyée ({e.Message})");
                pauseUntil = DateTime.UtcNow + RetryAfter;
                if (key != null) status("Site injoignable, nouvel essai dans 30 s.");
            } finally {
                sending.Release();
            }
        }

        // Retire la position du site : monture déconnectée, envoi désactivé ou N.I.N.A. fermé.
        private async Task WithdrawAsync(CancellationToken ct) {
            if (shownWith is not { } key) return;
            await client.ClearTelescopeAsync(key, ct).ConfigureAwait(false);
            shownWith = null;
            last = null;
        }

        /// <summary>Fermeture de N.I.N.A. : 3 s au plus.</summary>
        public async Task StopAsync() {
            stopped = true;
            timer.Dispose();
            try {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await sending.WaitAsync(cts.Token).ConfigureAwait(false);
                await WithdrawAsync(cts.Token).ConfigureAwait(false);
            } catch (Exception e) {
                Logger.Debug($"Planetarium : position non retirée ({e.Message})"); // elle s'effacera seule du site
            }
        }

        private TelescopeReport? Read() {
            var mount = equipment.Telescope.GetInfo();
            if (mount is not { Connected: true, Coordinates: { } c }) return null;
            var j = c.Transform(Epoch.J2000); // la monture peut donner des coordonnées du jour (JNOW)
            if (!double.IsFinite(j.RADegrees) || !double.IsFinite(j.Dec)) return null;

            var profile = profiles.ActiveProfile;
            var camera = equipment.Camera.GetInfo();
            var on = camera is { Connected: true, XSize: > 0, YSize: > 0 };
            int w = on ? camera!.XSize : profile.FramingAssistantSettings.CameraWidth, h = on ? camera!.YSize : profile.FramingAssistantSettings.CameraHeight;
            var pixel = on && camera!.PixelSize > 0 ? camera.PixelSize : profile.CameraSettings.PixelSize;
            var focal = profile.TelescopeSettings.FocalLength;
            var fw = TelescopeReport.Field(w, pixel, focal);
            var fh = TelescopeReport.Field(h, pixel, focal);

            var target = CurrentTarget();
            var rotator = equipment.Rotator.GetInfo();
            double? measured = rotator is { Connected: true, Synced: true } ? TelescopeReport.Angle(rotator.Position) : null;
            var (angle, source) = CameraAngle.Choose(measured, target == null ? null : TelescopeReport.Angle(target.PositionAngle),
                store.ReadAngles(profile.Id), TelescopeReport.Angle(360 - profile.FramingAssistantSettings.LastRotationAngle));
            // Retenu pour la suite. Pas pendant une rotation, pour ne pas écrire sur le disque toutes les 2 s.
            if (source != null && rotator is not { IsMoving: true }) store.SaveAngles(profile.Id, a => a with { Last = angle });
            var wheel = equipment.FilterWheel.GetInfo();
            return new TelescopeReport(Math.Round(((j.RADegrees % 360) + 360) % 360, 5), Math.Round(Math.Clamp(j.Dec, -90, 90), 5),
                TelescopeReport.StateOf(mount.AtPark, mount.Slewing, mount.TrackingEnabled), angle, source,
                fh == null ? null : fw, fw == null ? null : fh, TelescopeReport.Text(target?.TargetName, 100),
                wheel is { Connected: true } ? TelescopeReport.Text(wheel.SelectedFilter?.Name, 40) : null);
        }

        // Cible de l'étape en cours dans le séquenceur avancé. Facultatif : une erreur ici ne bloque pas l'envoi.
        private InputTarget? CurrentTarget() {
            try {
                if (!equipment.Sequence.Initialized) return null;
                foreach (var item in equipment.Sequence.GetAdvancedSequencerCurrentRunningItems()?.ToArray() ?? []) {
                    for (var p = item.Parent; p != null; p = p.Parent) {
                        if (p is IDeepSkyObjectContainer { Target: { } t }) return t;
                    }
                }
            } catch (Exception e) {
                Logger.Debug($"Planetarium : cible en cours inconnue ({e.Message})");
            }
            return null;
        }
    }
}
