namespace NetPrint.Socle.Droits;

// Comment un droit se lit dans l'ancienne source de droits
public abstract record TraductionAncienne
{
    // Option 1 à 8 d'un programme PRT000P1 ; pas de ligne = permis
    public sealed record Option : TraductionAncienne
    {
        public Option(string programme, int rang)
        {
            if (string.IsNullOrWhiteSpace(programme))
                throw new ArgumentException("Programme PRT000P1 obligatoire.", nameof(programme));
            if (rang is < 1 or > 8)
                throw new ArgumentOutOfRangeException(nameof(rang), rang, "Le rang d'une option PRT000P1 va de 1 à 8.");
            Programme = programme;
            Rang = rang;
        }

        public string Programme { get; }
        public int Rang { get; }
    }

    // Option 2 à 8 d'un programme, refusée aussi quand l'option Total est à « ** » ; pas de ligne = permis
    public sealed record OptionEtTotal : TraductionAncienne
    {
        public OptionEtTotal(string programme, int rang)
        {
            if (string.IsNullOrWhiteSpace(programme))
                throw new ArgumentException("Programme PRT000P1 obligatoire.", nameof(programme));
            if (rang is < 2 or > 8)
                throw new ArgumentOutOfRangeException(nameof(rang), rang, "Le rang d'une option PRT000P1 associée à Total va de 2 à 8.");
            Programme = programme;
            Rang = rang;
        }

        public string Programme { get; }
        public int Rang { get; }
    }

    // Accès à un module : refusé si l'un des programmes a l'option Total à « ** » ; pas de ligne = permis
    public sealed record AucunTotal : TraductionAncienne
    {
        public AucunTotal(params string[] programmes)
        {
            if (programmes is null || programmes.Length == 0 || programmes.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Au moins un programme PRT000P1 est obligatoire.", nameof(programmes));
            Programmes = programmes;
        }

        public string[] Programmes { get; }
    }

    // Refus par défaut : permis seulement s'il existe une ligne dont l'option Total n'est pas « ** »
    public sealed record LigneExigee(string Programme) : TraductionAncienne;

    public sealed record ToujoursPermis : TraductionAncienne;

    // Droit qui n'existe que dans le nouveau modèle (droits du serveur MCP) : l'ancien système ne le donne à personne
    public sealed record SeulementNouveau : TraductionAncienne;

    // Droit AUTO_* de USERS_TAB (tablettes), lu avec la conversion du module Atelier
    public sealed record Atelier(string Colonne) : TraductionAncienne;
}
