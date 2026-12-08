using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Impressions;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Societes;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Facturation.Services;

// =====================================================================
// Édition d'une facture : même périmètre que la consultation (représentant limité, PorteeFactures), calcul natif (CalculFacture), données de
// l'édition, PDF. N'écrit rien (le RPG posait FDBROU à chaque consultation : anomalie de ConsultationFactures). Facture déjà
// éditée en définitif : totaux de FAC080 (ceux de la comptabilité), le calcul ne sert qu'aux factures pas encore éditées.
// =====================================================================
internal sealed class EditionFacturesService(IConsultationFactures consultation, ConsultationFacturesDb2 lecture, CalculFacturesDb2 calcul,
    EditionFacturesDb2 donnees, EditionDefinitiveDb2 definitive, IDroits droits, ISocietes societes, IUtilisateurCourant utilisateur)
    : IEditionFactures
{
    // Refus de l'édition définitive (mêmes mots dans la saisie et la facturation automatique)
    public const string MessageRefusEdition = "Vous n'avez pas le droit d'éditer les factures en définitif (FAC200).";

    // Même périmètre que la consultation, droit d'éditer en définitif (ex-FAC200, option Total comme dans FAC400 R2) ; statut
    // contrôlé de nouveau sous verrou par EditionDefinitiveDb2
    public async Task EditerDefinitivementAsync(int numero, DateOnly date, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await droits.ExigerAsync(DroitsFacturationCatalogue.EditerDefinitif, MessageRefusEdition, ct);
        _ = await consultation.LireAsync(numero, date, ct) ?? throw new RegleMetierException($"La facture {numero} du {date:dd/MM/yyyy} n'existe pas ou ne vous est pas accessible.");
        await definitive.EditerAsync(u.Societe, numero, date, DateOnly.FromDateTime(DateTime.Today), ct);
    }

    // Représentant imposé lu ici, une fois
    public async Task<DocumentGenere> EditerAsync(int numero, DateOnly date, CancellationToken ct = default) =>
        await EditerAsync(numero, date, await droits.RepresentantImposeAsync(ct), ct);

    // Représentant imposé déjà lu par l'appelant (boucles de l'envoi et des messages inter-sociétés : lu une fois avant la
    // boucle) ; même périmètre et même refus que la consultation
    internal async Task<DocumentGenere> EditerAsync(int numero, DateOnly date, int? representant, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        _ = await lecture.LireAsync(u.Societe, representant, numero, date, ct) ?? throw new RegleMetierException($"La facture {numero} du {date:dd/MM/yyyy} n'existe pas ou ne vous est pas accessible.");
        var aCalculer = await calcul.LireAsync(u.Societe, numero, date, ct)
                        ?? throw new RegleMetierException($"La facture {numero} n'existe plus.");
        var totaux = CalculFacture.Calculer(aCalculer.Lignes, aCalculer.Conditions);
        if (aCalculer.Editee) totaux = ReglesEditionFacture.TotauxEnregistres(totaux, aCalculer);
        var lues = await donnees.LireAsync(u.Societe, numero, date, totaux.Echeance, ct)
                   ?? throw new RegleMetierException($"La facture {numero} n'existe plus.");
        var societe = await societes.LireIdentiteAsync(u.Societe, lues.EnTete.Enseigne, DocumentFacture.TypeLogo, ct);
        var nom = $"{(lues.EnTete.Avoir ? "Avoir" : "Facture")} {lues.EnTete.NumeroImprime}.pdf";
        return await Task.Run(() => DocumentsPdf.Generer(nom, new DocumentFacture(lues, totaux, societe)), ct);
    }
}
