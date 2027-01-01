using System.ComponentModel.Composition;
using NINA.Plugin;
using NINA.Plugin.Interfaces;

namespace Planetarium.Nina {

    /// <summary>Point d'entrée : N.I.N.A. lit la fiche du plugin dans AssemblyInfo.cs.</summary>
    [Export(typeof(IPluginManifest))]
    public class PlanetariumPlugin : PluginBase {
    }
}
