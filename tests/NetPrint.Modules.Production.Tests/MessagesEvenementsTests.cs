using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Messagerie;
using NetPrint.Socle.Donnees;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests;

// Lot P7f : e-mails internes des événements d'un dossier (TRTMSG)
public sealed class MessagesEvenementsTests
{
    private static readonly Destinataire Fabricant = new("FAB", "Fabricant", "fab@essai.fr");
    private static readonly Destinataire Representant = new("REP", "Représentant", "rep@essai.fr");
    private static readonly Dictionary<string, Destinataire> Profils = new()
    {
        ["FAB"] = Fabricant,
        ["P1"] = new("P1", "Profil 1", "p1@essai.fr"),
        ["P2"] = new("P2", "Profil 2", ""),
        ["P3"] = new("P3", "Profil 3", "P1@ESSAI.FR"),
    };

    private static ParametresMessage Parametres(bool fab, bool rep, bool prof) => new(fab, rep, prof, ["FAB", "P1", "P2", "P3", ""], "Retour BAG");

    [Fact]
    public void Destinataires_selon_DOS030_sans_doublon()
    {
        Assert.Equal(["fab@essai.fr", "rep@essai.fr", "p1@essai.fr"],
            MessagesEvenements.Destinataires(Parametres(true, true, true), Fabricant, Representant, Profils).Select(d => d.Email));
        // Profils seuls : le fabricant est prévenu comme profil, sans e-mail vide ni adresse déjà présente (casse ignorée)
        Assert.Equal(["fab@essai.fr", "p1@essai.fr"],
            MessagesEvenements.Destinataires(Parametres(false, false, true), Fabricant, Representant, Profils).Select(d => d.Email));
        Assert.Empty(MessagesEvenements.Destinataires(Parametres(false, false, false), Fabricant, Representant, Profils));
        // Représentant qui est le fabricant : une seule fois ; représentant sans profil : e-mail de sa fiche
        Assert.Single(MessagesEvenements.Destinataires(Parametres(true, true, false), Fabricant, Fabricant, Profils));
        // Fabricant non prévenu (TEEMFA = N) : le représentant de même profil l'est
        Assert.Single(MessagesEvenements.Destinataires(Parametres(false, true, false), Fabricant, Fabricant, Profils));
        Assert.Equal(["fiche@essai.fr"], MessagesEvenements.Destinataires(Parametres(false, true, false), null,
            new Destinataire("", "Rep", "fiche@essai.fr"), Profils).Select(d => d.Email));
    }

    [Fact]
    public void Objet_et_texte_du_message()
    {
        var (objet, texte) = MessagesEvenements.Message(new EvenementDossier("RBAT", "RETOUR BAG NON OK le 14/11/2026", "Couleur à revoir"),
            "Retour BAG", 24728, "V", "Étiquette", "CLIENT");
        Assert.Equal("Retour BAG NON OK 24728/V (CLIENT) : Retour BAG", objet);
        Assert.Equal("RETOUR BAG NON OK le 14/11/2026\nCouleur à revoir", texte);

        (objet, texte) = MessagesEvenements.Message(new EvenementDossier("RMAQ", "Tracé  retourné le 14/11/2026", ""), "", 24728, "", "Étiquette", "CLIENT");
        Assert.Equal("Dossier 24728 : Étiquette (CLIENT)", objet);
        Assert.Equal("Tracé  retourné le 14/11/2026\nClient : CLIENT", texte);
    }

    // Un envoi impossible ne remonte pas : l'enregistrement est déjà fait
    [Fact]
    public async Task Echec_d_envoi_trace_sans_exception()
    {
        var messagerie = Substitute.For<IMessagerie>();
        var service = new MessagesEvenements(new MessagesEvenementsDb2(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()),
            messagerie, NullLogger<MessagesEvenements>.Instance);
        await service.EnvoyerAsync(22, "ESSAI", 1, "", [], default);                              // rien à envoyer : pas de lecture
        await service.EnvoyerAsync(22, "ESSAI", 1, "", [new EvenementDossier("RBAT", "x", "")], default);   // base absente : tracé
        await messagerie.DidNotReceiveWithAnyArgs().EnvoyerAsync(default, default!, default, default);
    }

    // L'envoi part dans la file des travaux de fond, avec un libellé lisible dans les journaux ; rien à envoyer : rien de soumis
    [Fact]
    public void Envoi_soumis_a_la_file_des_travaux_de_fond()
    {
        var file = Substitute.For<NetPrint.Socle.Travaux.IFileTravaux>();
        var service = new MessagesEvenements(new MessagesEvenementsDb2(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()),
            Substitute.For<IMessagerie>(), NullLogger<MessagesEvenements>.Instance, file);

        service.Soumettre(22, "ESSAI", 24728, "V", []);
        file.DidNotReceiveWithAnyArgs().Soumettre(default!, default!);

        service.Soumettre(22, "ESSAI", 24728, "V", [new EvenementDossier("RBAT", "x", "")]);
        file.Received(1).Soumettre("E-mails des événements du dossier 24728/V", Arg.Any<Func<IServiceProvider, CancellationToken, Task>>());
    }

    // Lecture du contexte et des paramètres sur NP11F (sans envoi)
    [FactDb2]
    public async Task Contexte_et_parametres_lus()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var cmd = Db2Production.Commande(cnx, null,
            $"SELECT RDOSS, CCDCLE FROM {b}.AB001 WHERE RSOC = 22 AND CCTYPC = '2' ORDER BY CCDATA DESC, RDOSS DESC FETCH FIRST 1 ROW ONLY", []))
        await using (var rd = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim());
        }
        var donnees = new MessagesEvenementsDb2(BaseDeTest.Configuration);
        var contexte = await donnees.ContexteAsync(22, "NP11", numero, cle, default);
        Assert.NotNull(contexte);
        Assert.NotEqual("", contexte.Designation + contexte.Client);
        await donnees.ParametresAsync(22, "RBAT", default);                                        // paramétré ou non : la requête passe
        Assert.Empty(await donnees.ProfilsAsync(["", ""], default));
    }
}
