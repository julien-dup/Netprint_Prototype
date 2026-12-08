using NetPrint.Socle.Droits;

namespace NetPrint.Noyau.Droits;

// Droits déclarés par le Noyau lui-même (écrans d'administration)
public static class DroitsNoyau
{
    public const string ConnexionsMicrosoft = "administration.connexions";

    public static readonly IReadOnlyList<Droit> Tous =
    [
        new(ConnexionsMicrosoft, "Administrer les connexions Microsoft", "Administration", new TraductionAncienne.LigneExigee("PRTENTRA")),
    ];
}
