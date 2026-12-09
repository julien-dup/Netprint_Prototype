namespace NetPrint.Parcours;

// Connexion : un profil absent d'AI00F n'entre pas, comme dans MenuNetprint. Joué en mode démo avec base DB2 seulement :
// le mot de passe n'y est pas vérifié, et le profil fictif atteint le contrôle AI00F (sur une vraie application, l'IBM i
// le refuserait avant, et le test ne prouverait rien). Mot de passe factice : jamais le vrai pour un profil inventé.
[Collection(CollectionNavigateur.Nom)]
public class ConnexionTests(Navigateur navigateur)
{
    private const string ProfilInconnu = "ZZPARCOURS";

    [FactParcoursDemo]
    public async Task Un_profil_absent_d_AI00F_est_refuse()
    {
        await using var contexte = await navigateur.OuvrirSansSessionAsync();
        var page = await contexte.NewPageAsync();
        var refus = await Navigateur.ConnecterAsync(page, ProfilInconnu, "parcours", Environnement.Societe);
        Assert.NotNull(refus);
        Assert.Contains("pas déclaré dans NetPrint", refus);
    }

    // Société interdite au profil : refusée à la connexion, avec le même message qu'avant la conversion
    [FactParcoursDemo]
    public async Task Une_societe_interdite_au_profil_est_refusee()
    {
        if (Environnement.SocieteRefusee == "") return;   // pas de société interdite connue sur la base jouée
        await using var contexte = await navigateur.OuvrirSansSessionAsync();
        var page = await contexte.NewPageAsync();
        var refus = await Navigateur.ConnecterAsync(page, Environnement.Profil, Environnement.MotDePasse, Environnement.SocieteRefusee);
        Assert.NotNull(refus);
        Assert.Contains($"n'est pas autorisé sur la société {Environnement.SocieteRefusee}", refus);
    }
}
