using System.ComponentModel.Composition;
using System.Threading.Tasks;
using NINA.Plugin;
using NINA.Plugin.Interfaces;

namespace Planetarium.Nina {

    /// <summary>Point d'entrée : N.I.N.A. lit la fiche du plugin dans AssemblyInfo.cs.</summary>
    [Export(typeof(IPluginManifest))]
    public class PlanetariumPlugin : PluginBase {

        /// <summary>
        /// Panneau affiché aussi dans la page du plugin : le même objet que dans l'onglet Imaging (même connexion, même liste).
        /// N.I.N.A. crée la fiche et les panneaux séparément, d'où ce passage plutôt qu'un import.
        /// </summary>
        public PlanetariumDockable? Panel => PlanetariumDockable.Current;

        public override Task Teardown() => Panel?.StopAsync() ?? Task.CompletedTask;
    }
}
