using NetPrint.Socle.Session;

namespace NetPrint.Socle.Tests;

// Annuaire Microsoft de l'écran d'administration : adresse Graph, droits demandés au départ de /compte/entra, lecture de la réponse.
public class AnnuaireEntraTests
{
    [Fact]
    public void Adresse_de_recherche_encodee()
    {
        var adresse = AnnuaireEntra.AdresseRecherche(" Jean Dupont ");
        Assert.StartsWith("https://graph.microsoft.com/v1.0/users?$search=", adresse);
        Assert.Contains(Uri.EscapeDataString("\"displayName:Jean Dupont\" OR \"mail:Jean Dupont\""), adresse);
        Assert.EndsWith("&$select=id,displayName,mail,userPrincipalName&$top=25", adresse);
    }

    [Fact]
    public void Adresse_de_recherche_guillemets_echappes()
    {
        // Un guillemet saisi ne ferme pas la clause, et « & » ne crée pas de paramètre
        var adresse = AnnuaireEntra.AdresseRecherche("a\"b&$top=999");
        Assert.Contains(Uri.EscapeDataString("\"displayName:a\\\"b&$top=999\""), adresse);
        Assert.Single(adresse.Split("&$top="), s => s.StartsWith("25"));
    }

    [Fact]
    public void Seul_le_droit_de_l_annuaire_peut_etre_demande()
    {
        Assert.Equal(["openid", "profile", "offline_access", "User.ReadBasic.All"], AnnuaireEntra.DroitsDemandes("User.ReadBasic.All"));
        Assert.Null(AnnuaireEntra.DroitsDemandes("Mail.Read"));
        Assert.Null(AnnuaireEntra.DroitsDemandes(null));
    }

    [Fact]
    public void Adresse_d_autorisation_retour_local_seulement()
    {
        Assert.Equal("compte/entra?retour=%2Fadministration%2Fconnexions&scope=User.ReadBasic.All",
            AnnuaireEntra.AdresseAutorisation("/administration/connexions"));
        Assert.StartsWith("compte/entra?retour=%2F&", AnnuaireEntra.AdresseAutorisation("//autre.site"));
    }

    [Fact]
    public void Lecture_de_la_reponse_graph()
    {
        var liste = AnnuaireEntra.Lire("""
            { "value": [
              { "id": "7C9E6679-7425-40DE-944B-E07FC1F90AE7", "displayName": "Jean Dupont", "mail": "jd@client.fr", "userPrincipalName": "jd@client.onmicrosoft.com" },
              { "id": "a1b2c3d4-0000-4000-8000-000000000001", "displayName": "Invité", "mail": null, "userPrincipalName": "inv@client.fr" },
              { "id": "pas-un-guid", "displayName": "X" }
            ] }
            """);
        Assert.Equal(
            [new UtilisateurAnnuaire("7c9e6679-7425-40de-944b-e07fc1f90ae7", "Jean Dupont", "jd@client.fr"),
             new UtilisateurAnnuaire("a1b2c3d4-0000-4000-8000-000000000001", "Invité", "inv@client.fr")],
            liste);
    }
}
