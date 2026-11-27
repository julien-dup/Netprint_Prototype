namespace NetPrint.Parcours;

// Connexion : un profil absent d'AI00F n'entre pas, comme dans MenuNetprint. Profil fictif : en mode démo (n'importe quel
// mot de passe) il passe le contrôle IBM i et bute sur AI00F ; sur une application réelle, l'IBM i le refuse déjà.
// Demande une base DB2 (en mode démo sans base, rien n'est contrôlé).
[Collection(CollectionNavigateur.Nom)]
public class ConnexionTests(Navigateur navigateur)
{
    private const string ProfilInconnu = "ZZPARCOURS";

    [FactParcours]
    public async Task Un_profil_absent_d_AI00F_est_refuse()
    {
        await using var contexte = await navigateur.OuvrirSansSessionAsync();
        var page = await contexte.NewPageAsync();
        var refus = await Navigateur.ConnecterAsync(page, ProfilInconnu, Environnement.MotDePasse, Environnement.Societe);
        Assert.NotNull(refus);
        Assert.Matches("pas déclaré dans NetPrint|Profil ou mot de passe incorrect", refus);
    }
}
