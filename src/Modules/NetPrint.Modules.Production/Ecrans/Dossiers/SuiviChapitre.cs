namespace NetPrint.Modules.Production.Ecrans.Dossiers;

// Suivi des modifications non enregistrées d'un chapitre montré dans un onglet de la fiche du dossier (revue d'ergonomie du
// 16/11) : l'écran du chapitre le signale après chaque affichage ; la fiche n'est prévenue que d'un changement (repère « ● » sur
// l'onglet, confirmation avant de quitter la fiche).
public sealed class SuiviChapitre(string code, Action<string, bool> changement)
{
    public string Code { get; } = code;
    public bool Modifie { get; private set; }

    public void Signaler(bool modifie)
    {
        if (modifie == Modifie) return;
        Modifie = modifie;
        changement(Code, modifie);
    }
}
