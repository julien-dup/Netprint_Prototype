using System.Collections.Concurrent;

namespace NetPrint.Modules.Ventes.Services;

// Saisies de devis ouvertes dans l'application qui détiennent le verrou PRTLCK, par clé de verrou. PRTLCK ne connaît que le
// profil : sans ce registre, deux onglets du même profil se croiraient tous deux détenteurs, et fermer l'un libérerait le
// verrou de l'autre. Le jeton est propre à chaque saisie ; seule celle qui a pris la clé peut la rendre.
internal sealed class SaisiesDevisOuvertes
{
    private readonly ConcurrentDictionary<string, object> detentrices = new();

    public bool Prendre(string cleVerrou, object jeton) => detentrices.TryAdd(cleVerrou, jeton);

    public bool Ouverte(string cleVerrou) => detentrices.ContainsKey(cleVerrou);

    public void Rendre(string cleVerrou, object? jeton)
    {
        if (jeton is not null) detentrices.TryRemove(new KeyValuePair<string, object>(cleVerrou, jeton));
    }
}
