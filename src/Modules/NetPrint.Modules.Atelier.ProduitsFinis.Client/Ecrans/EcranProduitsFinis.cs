using Microsoft.AspNetCore.Components;
using NetPrint.Modules.Atelier.Partage.Composants;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Client.Ecrans;

// Base des écrans de la famille Produits finis : base commune de la tablette et service de la famille
public abstract class EcranProduitsFinis : EcranAtelier
{
    [Inject] protected IProduitsFinis Service { get; set; } = default!;

    // Compte rendu d'une opération : message, palettes créées (« Lots attribués » du terminal), avertissements
    protected void Afficher(OperationAtelier operation)
    {
        Information = operation.PalettesCreees.Count == 0
            ? operation.Message
            : $"{operation.Message} Palettes créées : {string.Join(", ", operation.PalettesCreees)}.";
        Avertissements = operation.Avertissements;
    }
}
