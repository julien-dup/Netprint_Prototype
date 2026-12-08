namespace NetPrint.Socle.Droits;

// Portée des données commerciales : Limitee = « mes dossiers », ceux de Representant (null = ne voit rien)
public sealed record Portee(bool Limitee, int? Representant)
{
    public static readonly Portee Tout = new(false, null);
}
