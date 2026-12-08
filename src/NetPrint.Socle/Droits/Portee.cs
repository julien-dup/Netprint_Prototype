namespace NetPrint.Socle.Droits;

// Portée des données commerciales : Limitee = « mes dossiers », ceux de Representant ; sans représentant (null ou 0) :
// seulement les dossiers sans représentant, comme aujourd'hui
public sealed record Portee(bool Limitee, int? Representant)
{
    public static readonly Portee Tout = new(false, null);
}
