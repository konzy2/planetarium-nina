using System.ComponentModel.Composition;
using System.Windows;

namespace Planetarium.Nina {

    /// <summary>Exporté pour que N.I.N.A. charge les modèles d'affichage du plugin.</summary>
    [Export(typeof(ResourceDictionary))]
    public partial class Templates : ResourceDictionary {
        public Templates() => InitializeComponent();
    }
}
