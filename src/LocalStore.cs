using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Planetarium.Nina {

    /// <summary>
    /// Clé d'accès et dernière liste de cibles, dans le dossier de l'utilisateur Windows.
    /// La clé est chiffrée (DPAPI) : illisible depuis une autre session ou un autre PC.
    /// Commun à tous les profils et à toutes les fenêtres de N.I.N.A.
    /// </summary>
    public sealed class LocalStore {
        private readonly string folder;
        private readonly Func<byte[], byte[]> protect, unprotect;

        public LocalStore(string folder, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect) {
            this.folder = folder;
            this.protect = protect;
            this.unprotect = unprotect;
        }

        private string KeyFile => Path.Combine(folder, "key.bin");
        private string SendFile => Path.Combine(folder, "send-telescope");
        private string AnglesFile => Path.Combine(folder, "camera-angles.json");
        private string CacheFile => Path.Combine(folder, "targets.json");

        public string? ReadToken() {
            try {
                return File.Exists(KeyFile) ? Encoding.UTF8.GetString(unprotect(File.ReadAllBytes(KeyFile))) : null;
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) {
                return null; // fichier abîmé ou copié d'un autre PC : il faudra se reconnecter
            }
        }

        public void SaveToken(string token) => Write(KeyFile, protect(Encoding.UTF8.GetBytes(token)));

        public void Clear() {
            foreach (var f in new[] { KeyFile, CacheFile, SendFile }) {
                try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }

        /// <summary>Envoi de la position du télescope : désactivé tant que l'utilisateur ne l'a pas demandé (présence du fichier).</summary>
        public bool SendTelescope {
            get => File.Exists(SendFile);
            set {
                try { if (value) Write(SendFile, Array.Empty<byte>()); else File.Delete(SendFile); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* le choix vaut alors jusqu'à la fermeture */ }
            }
        }

        private readonly object anglesLock = new();
        private Dictionary<Guid, SavedAngles>? angles; // par profil : chaque setup a son angle

        public SavedAngles ReadAngles(Guid profile) {
            lock (anglesLock) return LoadAngles().GetValueOrDefault(profile) ?? new SavedAngles(null, null);
        }

        public void SaveAngles(Guid profile, Func<SavedAngles, SavedAngles> change) {
            lock (anglesLock) {
                var all = LoadAngles();
                var old = all.GetValueOrDefault(profile) ?? new SavedAngles(null, null);
                var now = change(old);
                if (now == old) return;
                all[profile] = now;
                try { Write(AnglesFile, JsonSerializer.SerializeToUtf8Bytes(all)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* gardé jusqu'à la fermeture */ }
            }
        }

        private Dictionary<Guid, SavedAngles> LoadAngles() {
            if (angles != null) return angles;
            try {
                if (File.Exists(AnglesFile)) angles = JsonSerializer.Deserialize<Dictionary<Guid, SavedAngles>>(File.ReadAllBytes(AnglesFile));
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            return angles ??= new();
        }

        /// <summary>Dernière liste reçue, pour travailler sans Internet.</summary>
        public (TargetList List, DateTime SavedAt)? ReadTargets() {
            try {
                if (!File.Exists(CacheFile)) return null;
                var list = JsonSerializer.Deserialize<TargetList>(File.ReadAllBytes(CacheFile));
                return list?.Targets is null ? null : (list, File.GetLastWriteTime(CacheFile));
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) {
                return null;
            }
        }

        public void SaveTargets(TargetList list) {
            try { Write(CacheFile, JsonSerializer.SerializeToUtf8Bytes(list)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* copie de secours : sans gravité */ }
        }

        // Écriture en deux temps : jamais de fichier à moitié écrit.
        private void Write(string file, byte[] data) {
            Directory.CreateDirectory(folder);
            var tmp = $"{file}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, file, overwrite: true);
        }
    }
}
