using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Noyau.ListesDeChoix;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Tests.Noyau;

// Listes de choix du Noyau sur NP11F de test (lecture seule) : listes « Article », adresses du client et transporteurs. Le Noyau n'a pas encore de projet de
// tests : ses tests d'intégration sont ici (InternalsVisibleTo du Noyau).
public class ListesDeChoixTests
{
    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    [FactDb2]
    public async Task Articles_du_client_par_code_ou_designation()
    {
        var listes = new ListesDeChoixDb2(BaseDeTest.Configuration, new Utilisateur());
        var client = $"{BaseDeTest.CompteGeneral} {BaseDeTest.CompteClient}";
        // Un article du client d'essai et un mot d'au moins 3 lettres de sa désignation
        string article, mot;
        await using (var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2")))
        {
            await cnx.OpenAsync();
            await using var cmd = new OdbcCommand($"""
                SELECT AARTIC, ADES FROM {BaseDb2.Bibliotheque(BaseDeTest.Configuration)}.SPF010
                WHERE RSOC = ? AND AGEN = ? AND ACLI = ? AND ADES <> ' ' ORDER BY AARTIC
                """, cnx);
            cmd.Parameters.AddWithValue("s", BaseDeTest.Societe);
            cmd.Parameters.AddWithValue("g", BaseDeTest.CompteGeneral);
            cmd.Parameters.AddWithValue("c", BaseDeTest.CompteClient);
            await using var rd = await cmd.ExecuteReaderAsync();
            (article, mot) = ("", "");
            while (mot == "" && await rd.ReadAsync())
            {
                article = rd.GetString(0).Trim();
                mot = rd.GetString(1).Split(' ').FirstOrDefault(m => m.Length >= 3 && m.All(char.IsLetterOrDigit)) ?? "";
            }
            Assert.NotEqual("", mot);
        }

        // Recherche obligatoire : rien sans mot
        var vide = await listes.RechercherAsync(ListeChoix.Article, "", client);
        Assert.True(vide.RechercheObligatoire);
        Assert.Empty(vide.Lignes);

        // Par code, chez le client : l'article est trouvé (une ligne par indice), article et indice en codes
        var parCode = await listes.RechercherAsync(ListeChoix.Article, article, client);
        Assert.Contains(parCode.Lignes, l => l.Code == article && l.Codes.Count == 2 && l.Valeurs.Count == 5);

        // Par mot de la désignation : les articles de ce client seulement ; sans client, au moins autant
        var duClient = await listes.RechercherAsync(ListeChoix.Article, mot, client);
        Assert.NotEmpty(duClient.Lignes);
        Assert.Single(duClient.Lignes.Select(l => l.Valeurs[4]).Distinct());
        var tous = await listes.RechercherAsync(ListeChoix.Article, mot);
        Assert.True(tous.Lignes.Count >= duClient.Lignes.Count);

        // Même n° auxiliaire sous un autre compte général : aucun article de ce client
        var autreCompte = await listes.RechercherAsync(ListeChoix.Article, mot, $"{BaseDeTest.CompteGeneral + 1} {BaseDeTest.CompteClient}");
        Assert.Empty(autreCompte.Lignes);
    }

    [FactDb2]
    public async Task Transporteurs_en_entier_ou_par_nom_ou_numero()
    {
        var listes = new ListesDeChoixDb2(BaseDeTest.Configuration, new Utilisateur());
        // Petite liste : affichée en entier sans mot
        var tous = await listes.RechercherAsync(ListeChoix.Transporteur, "");
        Assert.False(tous.RechercheObligatoire);
        Assert.NotEmpty(tous.Lignes);
        var premier = tous.Lignes.First(l => l.Valeurs[1].Trim() != "");
        Assert.True(int.TryParse(premier.Code, out var numero));

        // Par n° (mot numérique) et par un mot du nom
        var parNumero = await listes.RechercherAsync(ListeChoix.Transporteur, numero.ToString());
        Assert.Contains(parNumero.Lignes, l => l.Code == premier.Code);
        var mot = premier.Valeurs[1].Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        var parNom = await listes.RechercherAsync(ListeChoix.Transporteur, mot);
        Assert.Contains(parNom.Lignes, l => l.Code == premier.Code);
    }

    [FactDb2]
    public async Task Adresses_du_client_d_envoi_de_l_arc_ou_de_livraison()
    {
        var listes = new ListesDeChoixDb2(BaseDeTest.Configuration, new Utilisateur());
        // Un client ayant à la fois des adresses de livraison (ALCONS = O) et des adresses qui n'en sont pas
        int gen, cli;
        HashSet<string> adressesArc = [], adressesLivraison = [];
        await using (var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2")))
        {
            await cnx.OpenAsync();
            var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
            await using (var cmd = new OdbcCommand($"""
                SELECT RGEN, RCLI FROM {b}.A500F WHERE RSOC = ? AND ALTAG <> '*'
                GROUP BY RGEN, RCLI HAVING SUM(CASE WHEN ALCONS = 'O' THEN 1 ELSE 0 END) > 0
                   AND SUM(CASE WHEN ALCONS = 'O' THEN 0 ELSE 1 END) > 0 AND COUNT(*) < 50
                ORDER BY RGEN, RCLI FETCH FIRST 1 ROWS ONLY
                """, cnx))
            {
                cmd.Parameters.AddWithValue("s", BaseDeTest.Societe);
                await using var rd = await cmd.ExecuteReaderAsync();
                Assert.True(await rd.ReadAsync());
                (gen, cli) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToInt32(rd.GetValue(1)));
            }
            await using (var cmd = new OdbcCommand($"""
                SELECT ALNLIG, ALEARC, ALCONS FROM {b}.A500F WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND ALTAG <> '*'
                """, cnx))
            {
                cmd.Parameters.AddWithValue("s", BaseDeTest.Societe);
                cmd.Parameters.AddWithValue("g", gen);
                cmd.Parameters.AddWithValue("c", cli);
                await using var rd = await cmd.ExecuteReaderAsync();
                while (await rd.ReadAsync())
                {
                    var n = Convert.ToString(rd.GetValue(0))!.Trim();
                    if (rd.GetString(1) == "O") adressesArc.Add(n);
                    if (rd.GetString(2) == "O") adressesLivraison.Add(n);
                }
            }
        }
        var client = $"{gen} {cli}";

        // Livraison : les adresses ALCONS = O du client, et elles seules ; ARC : les adresses ALEARC = O
        var livraison = await listes.RechercherAsync(ListeChoix.AdresseLivraison, "", client);
        Assert.Equal(adressesLivraison.Order(), livraison.Lignes.Select(l => l.Code).Order());
        var arc = await listes.RechercherAsync(ListeChoix.AdresseArc, "", client);
        Assert.Equal(adressesArc.Order(), arc.Lignes.Select(l => l.Code).Order());

        // Recherche par n° d'adresse
        var premiere = adressesLivraison.First();
        Assert.Contains((await listes.RechercherAsync(ListeChoix.AdresseLivraison, premiere, client)).Lignes, l => l.Code == premiere);

        // Sans client : rien, avec un message
        var sansClient = await listes.RechercherAsync(ListeChoix.AdresseLivraison, "", null);
        Assert.Empty(sansClient.Lignes);
        Assert.NotNull(sansClient.Message);
    }
}
