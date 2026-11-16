namespace NetPrint.Modules.Production.Ecrans.Dossiers;

// Suivi des modifications non enregistrées d'un chapitre montré dans un onglet de la fiche du dossier (revue d'ergonomie du
// 16/11) : l'écran du chapitre le signale après chaque affichage ; la fiche n'est prévenue que d'un changement (repère « ● » sur
// l'onglet, confirmation avant de quitter la fiche). L'écran inscrit aussi son enregistrement, pour « Enregistrer tout ».
public sealed class SuiviChapitre(string code, Action<string, bool> changement)
{
    private Func<Task>? enregistrer;
    private Func<bool>? modifications;

    public string Code { get; } = code;
    public bool Modifie { get; private set; }

    public void Inscrire(Func<Task> enregistrement, Func<bool> aDesModifications) =>
        (enregistrer, modifications) = (enregistrement, aDesModifications);

    public void Signaler(bool modifie)
    {
        if (modifie == Modifie) return;
        Modifie = modifie;
        changement(Code, modifie);
    }

    // Enregistre le chapitre s'il a des modifications ; vrai s'il n'en reste plus (refus : erreurs affichées par son écran)
    public async Task<bool> EnregistrerAsync()
    {
        if (enregistrer is null || modifications is null || !modifications()) return true;
        await enregistrer();
        var reste = modifications();
        Signaler(reste);
        return !reste;
    }
}
