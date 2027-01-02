using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NINA.Astrometry;
using NINA.Core.Enum;
using NINA.Core.Utility;
using NINA.Core.Utility.Notification;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Equipment.Interfaces.ViewModel;
using NINA.Profile.Interfaces;
using NINA.Sequencer.Interfaces.Mediator;
using NINA.WPF.Base.Interfaces.Mediator;
using NINA.WPF.Base.Interfaces.ViewModel;
using NINA.WPF.Base.ViewModel;

namespace Planetarium.Nina {

    /// <summary>
    /// Panneau « Planetarium » de l'onglet Imaging : connexion par code, liste des cibles, envoi au cadrage.
    /// Ne pilote aucun matériel (position du télescope : voir TelescopeSender, lecture seule). Une panne de réseau n'affiche qu'un message dans le panneau.
    /// </summary>
    [Export(typeof(IDockableVM))]
    public partial class PlanetariumDockable : DockableVM {
        private static readonly Uri Site = new("https://planetarium.konzy.space");
        private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(5);

        private readonly IApplicationMediator application;
        private readonly IFramingAssistantVM framing;
        private readonly PlanetariumClient client;
        private readonly LocalStore store;
        private readonly Timer timer, clockTimer;
        private readonly TelescopeSender sender;

        private string? token;
        private TargetList? targets;
        private CancellationTokenSource? pairing;
        private int refreshing; // 1 : lecture en cours (une seule à la fois)

        [ImportingConstructor]
        public PlanetariumDockable(IProfileService profileService, IApplicationMediator application, IFramingAssistantVM framing,
            ITelescopeMediator telescope, IRotatorMediator rotator, ICameraMediator camera, IFilterWheelMediator filterWheel, ISequenceMediator sequence)
            : this(profileService, application, framing, new Equipment(telescope, rotator, camera, filterWheel, sequence),
                new PlanetariumClient(Site), DefaultStore()) => Current = this;

        /// <summary>Panneau créé par N.I.N.A., réutilisé par la page du plugin.</summary>
        internal static PlanetariumDockable? Current { get; private set; }

        public PlanetariumDockable(IProfileService profileService, IApplicationMediator application, IFramingAssistantVM framing,
            Equipment equipment, PlanetariumClient client, LocalStore store) : base(profileService) {
            this.application = application;
            this.framing = framing;
            this.client = client;
            this.store = store;
            Title = "Planetarium";
            ImageGeometry = Icon();

            token = store.ReadToken();
            if (token != null) {
                // Dernière liste connue tout de suite, puis la version du site.
                if (store.ReadTargets() is { } saved) {
                    targets = saved.List;
                    Status = $"Liste du {saved.SavedAt:g}";
                }
                IsConnected = true;
                sendTelescope = store.SendTelescope;
                Rebuild();
            }
            LoadAngle();
            profileService.ProfileChanged += (_, _) => LoadAngle();
            sender = new TelescopeSender(profileService, equipment, client, store, () => SendTelescope ? token : null,
                s => SendStatus = s, key => { if (key == token) Forget(AccessRemoved); });
            clockTimer = new Timer(_ => Tick(), null, TimeSpan.Zero, TimeSpan.FromMinutes(1));
            timer = new Timer(_ => _ = RefreshAsync(), null, TimeSpan.Zero, RefreshEvery);
        }

        private const string AccessRemoved = "Accès retiré depuis le site : reconnecte-toi.";

        // Onglet Info (et non Outils) du panneau Imaging.
        public override bool IsTool => false;

        [ObservableProperty] private bool isConnected;
        [ObservableProperty] private bool isPairing;
        [ObservableProperty] private string userCode = "";
        [ObservableProperty] private string pairingAddress = "";
        [ObservableProperty] private string status = "";
        [ObservableProperty] private string account = "";
        [ObservableProperty] private string emptyText = "";
        [ObservableProperty] private IReadOnlyList<TargetGroup> groups = Array.Empty<TargetGroup>();
        [ObservableProperty] private string filter = "";
        [ObservableProperty] private bool showHidden;

        /// <summary>Position du télescope envoyée au site (désactivé par défaut).</summary>
        [ObservableProperty] private bool sendTelescope;
        [ObservableProperty] private string sendStatus = "";

        /// <summary>Angle saisi pour une caméra fixe, propre au profil. Vide : automatique.</summary>
        [ObservableProperty] private string cameraAngle = "";
        [ObservableProperty] private string cameraAngleStatus = "";

        /// <summary>Pour les courbes d'altitude : nuit vue du lieu du profil, et heure actuelle (UTC).</summary>
        [ObservableProperty] private Night? night;
        [ObservableProperty] private DateTime clock;

        private object? nightKey;

        // Chaque minute : l'heure avance ; nouvelle nuit, nouveau lieu ou nouvel horizon si le profil a changé.
        private void Tick() {
            try {
                var now = DateTime.UtcNow;
                var site = profileService.ActiveProfile.AstrometrySettings;
                var horizon = site.Horizon;
                var n = Night.At(now, site.Latitude, site.Longitude, horizon == null ? null : az => horizon.GetAltitude(az));
                var key = (site.Latitude, site.Longitude, horizon, n.Start);
                if (!key.Equals(nightKey)) {
                    nightKey = key;
                    Night = n;
                }
                Clock = now;
            } catch (Exception e) {
                Logger.Debug($"Planetarium : courbes d'altitude indisponibles ({e.Message})");
            }
        }

        private void LoadAngle() => CameraAngle = Nina.CameraAngle.Format(store.ReadAngles(profileService.ActiveProfile.Id).Manual);

        partial void OnCameraAngleChanged(string value) {
            var (ok, angle) = Nina.CameraAngle.Parse(value);
            CameraAngleStatus = ok ? "" : "Écris un nombre entre -360 et 360, ou laisse vide.";
            if (ok) store.SaveAngles(profileService.ActiveProfile.Id, a => a with { Manual = angle });
        }

        partial void OnSendTelescopeChanged(bool value) {
            if (IsConnected) store.SendTelescope = value;
            SendStatus = value ? "En attente de la monture…" : "";
        }

        /// <summary>N.I.N.A. se ferme : le télescope disparaît du site.</summary>
        internal Task StopAsync() => sender.StopAsync();

        partial void OnFilterChanged(string value) => Rebuild();
        partial void OnShowHiddenChanged(bool value) => Rebuild();

        /// <summary>Nom de ce PC dans « Appareils reliés ».</summary>
        public string DeviceName { get; } = $"N.I.N.A. ({Environment.MachineName})";

        private void Rebuild() {
            Account = targets?.User ?? "";
            var all = targets?.Targets ?? new List<SavedTarget>();
            Groups = TargetFormat.Group(all, Filter, ShowHidden);
            EmptyText = Groups.Count > 0 || targets == null ? ""
                : all.Count == 0 ? "Aucune cible enregistrée sur le site."
                : Filter.Trim().Length > 0 ? "Aucune cible ne correspond."
                : "Toutes tes catégories sont masquées.";
        }

        // ---------- Connexion ----------

        [RelayCommand]
        private async Task Connect() {
            if (IsPairing || IsConnected) return;
            IsPairing = true;
            UserCode = "";
            PairingAddress = "";
            Status = "Connexion au site…";
            using var cts = pairing = new CancellationTokenSource();
            try {
                var p = await client.StartPairingAsync(DeviceName, cts.Token);
                var page = new Uri(Site, p.Path);
                UserCode = p.UserCode;
                PairingAddress = page.ToString();
                Status = "En attente de ton accord dans le navigateur…";
                OpenBrowser(page);
                var r = await client.WaitForApprovalAsync(p, cts.Token);
                if (r.State == PairingState.Accepted) {
                    store.SaveToken(r.Token!);
                    token = r.Token;
                    IsConnected = true;
                    Status = "Connecté, lecture des cibles…";
                    await RefreshAsync();
                } else {
                    Status = r.State == PairingState.Denied ? "Demande refusée." : "Le code a expiré, recommence.";
                }
            } catch (OperationCanceledException) when (cts.IsCancellationRequested) {
                Status = "";
            } catch (Exception e) {
                Logger.Error("Planetarium : connexion impossible", e);
                Status = PlanetariumClient.IsNetworkError(e, cts.Token) ? "Site injoignable, réessaie." : $"Connexion impossible : {e.Message}";
            } finally {
                pairing = null;
                IsPairing = false;
            }
        }

        [RelayCommand]
        private void CancelConnect() => pairing?.Cancel();

        [RelayCommand]
        private void OpenPairingPage() {
            if (Uri.TryCreate(PairingAddress, UriKind.Absolute, out var page)) OpenBrowser(page);
        }

        [RelayCommand]
        private void OpenDevicesPage() => OpenBrowser(new Uri(Site, "/manage.html#appareils"));

        [RelayCommand]
        private async Task Disconnect() {
            var old = token;
            Forget("");
            if (old == null) return;
            try {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await client.RevokeAsync(old, cts.Token);
            } catch (Exception e) {
                Logger.Warning($"Planetarium : clé non supprimée du site ({e.Message})");
                Status = "Déconnecté ici. Site injoignable : retire aussi l'appareil depuis le site.";
            }
        }

        private void Forget(string message) {
            token = null;
            targets = null;
            store.Clear();
            IsConnected = false;
            SendTelescope = false;
            Status = message;
            Rebuild();
        }

        private void OpenBrowser(Uri page) {
            try {
                Process.Start(new ProcessStartInfo(page.ToString()) { UseShellExecute = true })?.Dispose();
            } catch (Exception e) {
                Logger.Warning($"Planetarium : navigateur non ouvert ({e.Message})");
                Status = $"Navigateur introuvable. Ouvre {page}";
            }
        }

        // ---------- Cibles ----------

        [RelayCommand]
        private Task Refresh() => RefreshAsync();

        private async Task RefreshAsync() {
            var key = token;
            if (key == null || Interlocked.Exchange(ref refreshing, 1) == 1) return;
            try {
                var list = await client.GetTargetsAsync(key, CancellationToken.None);
                if (key != token) return; // déconnecté entre-temps
                targets = list;
                store.SaveTargets(list);
                Rebuild();
                Status = $"{list.User} · à jour à {DateTime.Now:t}";
            } catch (AccessRevokedException) {
                if (key == token) Forget(AccessRemoved);
            } catch (Exception e) {
                // Pas de notification : la séquence en cours ne doit pas être dérangée.
                Logger.Debug($"Planetarium : lecture impossible ({e.Message})");
                if (key == token) Status = targets == null ? "Site injoignable." : "Site injoignable : dernière liste reçue.";
            } finally {
                Interlocked.Exchange(ref refreshing, 0);
            }
        }

        /// <summary>Même chemin que le bouton de l'atlas de N.I.N.A. : l'angle voyage avec la cible, avant le chargement de l'image.</summary>
        [RelayCommand]
        private async Task SendToFraming(TargetRow? row) {
            if (row == null) return;
            try {
                var profile = profileService.ActiveProfile;
                application.ChangeTab(ApplicationTab.FRAMINGASSISTANT);
                await framing.SetCoordinates(ToDeepSkyObject(row.Target, profile.AstrometrySettings.Horizon,
                    profile.FramingAssistantSettings.LastRotationAngle));
            } catch (Exception e) {
                Logger.Error($"Planetarium : envoi de « {row.Target.Name} » au cadrage", e);
                Notification.ShowError($"Planetarium : impossible d'envoyer « {row.Target.Name} » au cadrage.");
            }
        }

        /// <summary>lastRectangleAngle : dernier angle du cadrage (sens inverse), gardé si la cible n'a pas de rotation.</summary>
        internal static DeepSkyObject ToDeepSkyObject(SavedTarget t, NINA.Core.Model.CustomHorizon? horizon, double lastRectangleAngle) =>
            new(t.Name, new Coordinates(Angle.ByDegree(t.RaDeg), Angle.ByDegree(t.DecDeg), Epoch.J2000), horizon) {
                RotationPositionAngle = AstroUtil.EuclidianModulus(t.PositionAngle ?? 360 - lastRectangleAngle, 360),
            };

        private static LocalStore DefaultStore() => new(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NINA", "Planetarium"),
            b => ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser),
            b => ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser));

        // Petite planète à anneau. Figée : le panneau peut être créé hors du fil de l'interface.
        private static GeometryGroup Icon() {
            var g = new GeometryGroup { FillRule = FillRule.Nonzero };
            g.Children.Add(Geometry.Parse("M12,6 A6,6 0 1 1 11.99,6 Z"));
            g.Children.Add(Geometry.Parse("M1,17 C0,14 4,11 6,10 L6,11 C4,12.5 2.5,14.5 3,15.5 C4,17.5 20,10 21,8 C21.5,7 20,6.7 18,7 L17.3,6.2 C20,5.3 23,5.5 23,7.5 C23,11.5 3,21 1,17 Z"));
            g.Freeze();
            return g;
        }
    }
}
