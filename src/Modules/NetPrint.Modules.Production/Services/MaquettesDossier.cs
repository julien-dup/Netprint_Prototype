using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Suivi des maquettes envoyées au client pour un dossier (DOSMAQ, lot P7c ; ABMAQ) : par maquette, date d'envoi, date de retour,
// relance (date ou nombre de jours) et observation. Accessible si l'en-tête prévoit une maquette (AB001.CCMAQ = O), en lecture
// seule si le dossier est soldé.
// Contrôles (SPCTL) : retour, relance, jours ou observation exigent un envoi ; retour et relance pas avant l'envoi ; relance par
// date ou par jours ; une maquette n'est envoyée que si la précédente l'est ; une maquette retournée (envoi et retour) ne se
// modifie plus.
// Enregistrement (SPSOR), une transaction : lignes ABMAQ gardées à leur n° (le RPG supprimait tout et renumérotait, et ne
// permettait pas plus de 5 maquettes) ; envoi nouveau : événement EEPR « Tracé envoyé le » et marqueur MAQ statut 3 ; retour
// nouveau : événement RMAQ « Tracé retourné le » et marqueur MAQ statut 4 (le RPG réécrivait le statut 3 à chaque validation) ;
// historique « BT ». E-mails de TRTMSG (destinataires DOS030) : à faire, comme pour le BAG.
// =====================================================================
public interface IMaquettesDossier
{
    Task<MaquettesLues?> LireAsync(int numero, string cle, CancellationToken ct = default);

    Task EnregistrerAsync(int numero, string cle, IReadOnlyList<Maquette> maquettes, string empreinte, CancellationToken ct = default);
}

public sealed record MaquettesLues(int Numero, string Cle, string Designation, bool Solde, bool MaquettePrevue, bool Modifiable,
    IReadOnlyList<Maquette> Maquettes, string Empreinte);

public sealed class Maquette
{
    public int Ligne { get; set; }                      // F9LIG ; 0 : nouvelle
    public DateOnly? Envoi { get; set; }
    public DateOnly? Retour { get; set; }
    public DateOnly? Relance { get; set; }
    public int? JoursRelance { get; set; }
    public string Observation { get; set; } = "";

    public bool Vide => Envoi is null && Retour is null && Relance is null && JoursRelance is not > 0 && Observation.Trim() == "";
    public bool Retournee => Envoi is not null && Retour is not null;

    public Maquette Copier() => (Maquette)MemberwiseClone();
}

public sealed record ErreurMaquette(int Ligne, string Zone, string Message);

public sealed class SaisieMaquettesInvalideException(IReadOnlyList<ErreurMaquette> erreurs) : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurMaquette> Erreurs { get; } = erreurs;
}

internal sealed class MaquettesDossierService(MaquettesDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur,
    MessagesEvenements messages)
    : IMaquettesDossier
{
    public async Task<MaquettesLues?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && lu.MaquettePrevue && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Maquettes) };
    }

    public async Task EnregistrerAsync(int numero, string cle, IReadOnlyList<Maquette> maquettes, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var c = UrlsProduction.CleLue(cle);
        var representant = await tiers.RepresentantImposeAsync(ct);
        var lu = await donnees.LireAsync(u.Societe, numero, c, representant, ct)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{c} n'existe plus ou ne vous est pas accessible.");
        if (lu.Solde) throw new RegleMetierException("Le dossier est soldé : ses maquettes ne peuvent plus être modifiées.");
        if (!lu.MaquettePrevue) throw new RegleMetierException("L'en-tête du dossier ne prévoit pas de maquette.");
        var m = Normaliser(maquettes);
        var erreurs = Controler(m, lu.Maquettes);
        if (erreurs.Count > 0) throw new SaisieMaquettesInvalideException(erreurs);
        var evenements = new List<EvenementDossier>();
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, c, m, empreinte, Empreinte, representant, ct, evenements);
        messages.Soumettre(u.Societe, u.Profil, numero, c, evenements);                 // TRTMSG, après la transaction
    }

    internal static string Empreinte(IEnumerable<Maquette> maquettes) => string.Join("§", maquettes.Where(x => !x.Vide)
        .Select(x => string.Join("|", x.Ligne, x.Envoi, x.Retour, x.Relance, x.JoursRelance, x.Observation)));

    // Lignes vides gardées (index des erreurs = index de l'écran) ; elles ne sont pas enregistrées
    internal static List<Maquette> Normaliser(IReadOnlyList<Maquette> maquettes) => [.. maquettes.Select(x =>
    {
        var c = x.Copier();
        c.Observation = c.Observation.Trim();
        if (c.JoursRelance == 0) c.JoursRelance = null;               // négatif : refusé au contrôle
        return c;
    })];

    internal static List<ErreurMaquette> Controler(IReadOnlyList<Maquette> maquettes, IReadOnlyList<Maquette> enBase)
    {
        var erreurs = new List<ErreurMaquette>();
        var retournees = enBase.Where(x => x.Retournee).ToDictionary(x => x.Ligne);
        var precedenteEnvoyee = true;
        for (var i = 0; i < maquettes.Count; i++)
        {
            var m = maquettes[i];
            if (m.Ligne > 0 && retournees.TryGetValue(m.Ligne, out var r) && Empreinte([m]) != Empreinte([r]))
                erreurs.Add(new(i, "Ligne", "Une maquette retournée ne se modifie plus."));
            if (m.Vide) continue;
            if (m.Envoi is null)
                erreurs.Add(new(i, "Envoi", "Retour, relance et observation demandent une date d'envoi."));
            else if (!precedenteEnvoyee)
                erreurs.Add(new(i, "Envoi", "La maquette précédente n'est pas encore envoyée."));
            if (m.Retour is { } ret && m.Envoi is { } e1 && ret < e1)
                erreurs.Add(new(i, "Retour", "La date de retour précède l'envoi."));
            if (m.Relance is { } rel && m.Envoi is { } e2 && rel < e2)
                erreurs.Add(new(i, "Relance", "La relance précède l'envoi."));
            if (m.Relance is not null && m.JoursRelance is > 0)
                erreurs.Add(new(i, "Relance", "Relance : une date ou un nombre de jours, pas les deux."));
            if (m.JoursRelance is > 99 or < 0) erreurs.Add(new(i, "Relance", "Le nombre de jours de relance va de 1 à 99."));
            if (m.Observation.Length > 30) erreurs.Add(new(i, "Observation", "L'observation fait 30 caractères au plus."));
            precedenteEnvoyee = m.Envoi is not null;
        }
        // Une maquette retournée ne se retire pas non plus
        foreach (var r in retournees.Values.Where(r => maquettes.All(x => x.Ligne != r.Ligne || x.Vide)))
            erreurs.Add(new(-1, "Ligne", $"La maquette {r.Ligne}, retournée, ne peut pas être retirée."));
        return erreurs;
    }

    // Textes de l'événement du dossier, tels que TRTMSG les écrit (travail DOSMAQ : « Tracé » + article à blanc, d'où le double
    // espace ; jour et mois sans zéro, comme %CHAR)
    internal static string TexteEvenement(string type, DateOnly date) =>
        $"Tracé  {(type == "RMAQ" ? "retourné" : "envoyé")} le {date.Day}/{date.Month}/{date.Year}";
}
