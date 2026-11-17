using System.Collections.Concurrent;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;

namespace NetPrint.Modules.Production.Ecrans.Dossiers;

// Critères et liste des dossiers de fabrication conservés pendant la session (retour de la fiche à la liste)
public sealed class EtatListeDossiers
{
    public CriteresDossiers Criteres { get; set; } = new();
    public ResultatRecherche<DossierResume>? Resultat { get; set; }
    // Zone « Plus de critères » ouverte : gardée au retour sur la liste, sinon les critères qui y sont saisis semblent effacés
    // (revue du 16/11)
    public bool PlusDeCriteres { get; set; }
}

// Dernière liste de chaque utilisateur (société et profil), gardée par l'application au-delà de la session de l'écran (revue du
// 16/11 : la liste revenait vide quand la session de l'écran était recréée : page rechargée, reconnexion, erreur). En mémoire de
// l'application seulement (perdue à son redémarrage) : rien n'est stocké dans le navigateur ni en base.
public sealed class MemoireListesDossiers
{
    private readonly ConcurrentDictionary<string, EtatListeDossiers> etats = new();

    public static string Cle(int societe, string profil) => $"{societe}|{profil.Trim().ToUpperInvariant()}";

    // Reprend la dernière liste de l'utilisateur dans un état encore vide (critères copiés), puis garde celui-ci (même objet :
    // critères et résultat suivent sans autre appel)
    public void Associer(string cle, EtatListeDossiers etat)
    {
        if (etat.Resultat is null && etats.TryGetValue(cle, out var dernier) && !ReferenceEquals(dernier, etat))
            (etat.Criteres, etat.Resultat, etat.PlusDeCriteres) = (dernier.Criteres.Copier(), dernier.Resultat, dernier.PlusDeCriteres);
        etats[cle] = etat;
    }
}
