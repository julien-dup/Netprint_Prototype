using System.Text;
using NetPrint.Noyau.Droits.Nouveau;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits.Reprise;

// Différence entre ce que l'application répond aujourd'hui et ce que répondrait le nouveau modèle
public sealed record EcartReprise(string Profil, int Societe, string Sujet, string Aujourdhui, string Demain);

// =====================================================================
// Rapport de la reprise (conception § 5.9) : ce qu'elle a construit, ce qu'elle n'a pas pu reprendre, et les écarts entre
// la réponse d'aujourd'hui et celle de demain, profil par profil et société par société. La réponse d'aujourd'hui vient des
// vrais lecteurs de l'application (droits, sociétés, portée), qui relisent la base, pas de la photographie qui a servi à
// construire le modèle (la traduction d'un droit vers l'ancien système, elle, est la même des deux côtés : elle est
// prouvée à part, par les tests d'équivalence de chaque module). La comparaison ne porte que sur les droits du catalogue. La bascule d'un client attend un rapport sans écart, ou des écarts acceptés.
// =====================================================================
public sealed class RapportReprise
{
    public required ResultatReprise Reprise { get; init; }
    public required AncienSysteme Ancien { get; init; }
    public List<EcartReprise> Ecarts { get; } = [];
    public int ComparaisonsSocietes { get; set; }
    public int ComparaisonsDroits { get; set; }
    public int ComparaisonsPortee { get; set; }
    public int SocietesRefuseesAujourdhui { get; set; }
    public int DroitsRefusesAujourdhui { get; set; }
    public int PorteesLimiteesAujourdhui { get; set; }

    // Renseigné quand la reprise a été écrite dans les tables (null : simulation)
    public BilanReprise? Ecriture { get; set; }

    public static async Task<RapportReprise> ComparerAsync(AncienSysteme ancien, ResultatReprise reprise, ISourceDroits aujourdhui,
        IDroitsSocietes societesAujourdhui, CancellationToken ct = default)
    {
        var rapport = new RapportReprise { Reprise = reprise, Ancien = ancien };
        var demain = new SourceDroitsNouvelle(reprise.Modele);
        var droitPortee = reprise.DroitsRepris.FirstOrDefault(d => d.SensiblePortee);

        foreach (var profil in ancien.Profils)
        {
            // Aujourd'hui les droits ne dépendent pas de la société : lus une fois par profil
            var permisAujourdhui = new HashSet<string>(StringComparer.Ordinal);
            var u0 = new UtilisateurConnecte(profil.Profil, ancien.Societes.Select(s => s.Numero).FirstOrDefault(), "", 0);
            foreach (var droit in reprise.DroitsRepris)
                if (await aujourdhui.PeutAsync(u0, droit, ct)) permisAujourdhui.Add(droit.Code);

            foreach (var societe in ancien.Societes)
            {
                var autoriseAujourdhui = await societesAujourdhui.ProfilAutoriseAsync(societe.Numero, profil.Profil, ct);
                var autoriseDemain = demain.Presence(societe.Numero, profil.Profil) is not null;
                rapport.ComparaisonsSocietes++;
                if (!autoriseAujourdhui) rapport.SocietesRefuseesAujourdhui++;
                if (autoriseAujourdhui != autoriseDemain)
                    rapport.Ecarts.Add(new(profil.Profil, societe.Numero, "accès à la société", OuiNon(autoriseAujourdhui), OuiNon(autoriseDemain)));
                if (!autoriseAujourdhui || !autoriseDemain) continue;

                var u = new UtilisateurConnecte(profil.Profil, societe.Numero, societe.Nom, 0);
                foreach (var droit in reprise.DroitsRepris)
                {
                    var avant = permisAujourdhui.Contains(droit.Code);
                    var apres = demain.Peut(societe.Numero, profil.Profil, droit.Code);
                    rapport.ComparaisonsDroits++;
                    if (!avant) rapport.DroitsRefusesAujourdhui++;
                    if (avant != apres) rapport.Ecarts.Add(new(profil.Profil, societe.Numero, droit.Code, OuiNon(avant), OuiNon(apres)));
                }

                if (droitPortee is null) continue;
                var porteeAvant = await aujourdhui.PorteeAsync(u, droitPortee, ct);
                var porteeApres = demain.Portee(societe.Numero, profil.Profil);
                rapport.ComparaisonsPortee++;
                if (porteeAvant.Limitee) rapport.PorteesLimiteesAujourdhui++;
                // Plusieurs lignes B000F divergentes : la lecture d'aujourd'hui en prend une au hasard, la reprise l'a signalé
                // (« Représentant à trancher ») ; l'écart est listé pour que l'administrateur tranche
                if (porteeAvant != porteeApres)
                    rapport.Ecarts.Add(new(profil.Profil, societe.Numero, "portée des données", Lisible(porteeAvant), Lisible(porteeApres)));
            }
        }
        return rapport;
    }

    private static string OuiNon(bool permis) => permis ? "permis" : "refusé";

    private static string Lisible(Portee p) => !p.Limitee ? "tous les dossiers" : $"ses dossiers (représentant {p.Representant ?? 0})";

    public string Texte()
    {
        var m = Reprise.Modele;
        var t = new StringBuilder();
        t.AppendLine(Ecriture is null ? "REPRISE DES DROITS — SIMULATION (rien n'est écrit)" : "REPRISE DES DROITS — ÉCRITE DANS LES TABLES");
        if (Ecriture is { } e0)
            t.AppendLine($"  utilisateurs : {e0.UtilisateursCrees} créés, {e0.UtilisateursGardes} gardés, {e0.UtilisateursRetires} retirés ; services : "
                         + $"{e0.ServicesCrees} créés, {e0.ServicesGardes} gardés, {e0.ServicesRetires} retirés ; la comparaison porte sur le modèle relu dans la base");
        t.AppendLine();
        t.AppendLine("Périmètre de la comparaison");
        t.AppendLine($"  {Reprise.DroitsRepris.Count} droits du catalogue (modules déjà convertis au service unique), l'accès aux sociétés et la portée.");
        var aConvertir = Reprise.Constats.Count(c => c.Nature == RepriseDroits.InterdictionModuleAConvertir);
        var horsWeb = Reprise.Constats.Count(c => c.Nature == RepriseDroits.InterdictionHorsWeb);
        t.AppendLine($"  HORS comparaison : {aConvertir} programme(s) à interdictions lus par des modules du web pas encore convertis ; "
                     + $"{horsWeb} programme(s) à interdictions que le web ne lit pas (5250, WinDev) ; tablettes ; connexions Microsoft.");
        t.AppendLine("  Un rapport sans écart ne dit rien de ce qui est hors comparaison.");
        t.AppendLine();
        t.AppendLine("Ancien système lu");
        t.AppendLine($"  {Ancien.Profils.Count} profils (AI00F), dont {Ancien.Profils.Count(p => p.Groupe == "")} sans groupe ; "
                     + $"{Ancien.Profils.Select(p => p.Groupe).Where(g => g != "").Distinct().Count()} groupes ; {Ancien.Societes.Count} sociétés (AA0007)");
        t.AppendLine($"  {Ancien.Lignes.Count} lignes de droits (PRT000P1) sur {Ancien.Lignes.Select(l => l.Programme).Distinct().Count()} programmes ; "
                     + $"{Ancien.Representants.Count} liens profil → représentant (B000F), dont {Ancien.Representants.Count(r => r.Limite)} limités");
        t.AppendLine();
        t.AppendLine("Nouveau modèle construit");
        t.AppendLine($"  {m.Utilisateurs.Count} utilisateurs ; {m.Presences.Count} présences (utilisateur × société) ; {m.Services.Count} services ; "
                     + $"{Reprise.DroitsRepris.Count} droits du catalogue repris ; {m.Exceptions.Count} exceptions");
        foreach (var s in m.Services)
        {
            var membres = m.Affectations.Where(a => a.Service == s.Id).Select(a => a.Utilisateur).Distinct().Count();
            var droits = m.DroitsDeService.Count(d => d.Service == s.Id);
            t.AppendLine($"  Service « {s.Nom} » : {membres} membre(s), {droits} droit(s) sur {Reprise.DroitsRepris.Count}"
                         + (s.MembresLimites ? ", membres limités à leurs dossiers" : ""));
            var refuses = Reprise.DroitsRepris.Select(d => d.Code).Except(m.DroitsDeService.Where(d => d.Service == s.Id).Select(d => d.Droit)).ToList();
            if (refuses.Count > 0) t.AppendLine($"    ne donne pas : {string.Join(", ", refuses)}");
        }
        t.AppendLine();
        t.AppendLine("Exceptions personnelles (par utilisateur, identiques sur chacune de ses sociétés)");
        var parUtilisateur = m.Exceptions.GroupBy(e => e.Utilisateur).OrderBy(g => g.Key).ToList();
        if (parUtilisateur.Count == 0) t.AppendLine("  aucune");
        foreach (var g in parUtilisateur)
        {
            var code = m.Presences.First(p => p.Utilisateur == g.Key).Code;
            var enPlus = g.Where(e => e.EnPlus).Select(e => e.Droit).Distinct().Order(StringComparer.Ordinal).ToList();
            var enMoins = g.Where(e => !e.EnPlus).Select(e => e.Droit).Distinct().Order(StringComparer.Ordinal).ToList();
            t.AppendLine($"  {code} :" + (enPlus.Count > 0 ? $" en plus : {string.Join(", ", enPlus)}" : "")
                         + (enMoins.Count > 0 ? $" en moins : {string.Join(", ", enMoins)}" : ""));
        }
        t.AppendLine();
        t.AppendLine("Sociétés et portée");
        t.AppendLine($"  {m.Presences.Count} présences sur {Ancien.Profils.Count * Ancien.Societes.Count} possibles ; "
                     + $"{m.Presences.Count(p => p.Portee == PorteeReglee.MesDossiers)} limitées à « mes dossiers »");
        t.AppendLine();
        t.AppendLine($"Constats ({Reprise.Constats.Count})");
        foreach (var g in Reprise.Constats.GroupBy(c => c.Nature))
        {
            t.AppendLine($"  {g.Key} ({g.Count()})");
            foreach (var c in g) t.AppendLine($"    {c.Sujet} — {c.Detail}");
        }
        t.AppendLine();
        t.AppendLine("Comparaison avec les réponses d'aujourd'hui");
        t.AppendLine($"  accès aux sociétés : {ComparaisonsSocietes} comparaisons, dont {SocietesRefuseesAujourdhui} refus aujourd'hui");
        t.AppendLine($"  droits : {ComparaisonsDroits} comparaisons, dont {DroitsRefusesAujourdhui} refus aujourd'hui");
        t.AppendLine($"  portée : {ComparaisonsPortee} comparaisons, dont {PorteesLimiteesAujourdhui} limitées aujourd'hui");
        t.AppendLine($"  ÉCARTS : {Ecarts.Count}");
        foreach (var e in Ecarts)
            t.AppendLine($"    {e.Profil}, société {e.Societe}, {e.Sujet} : aujourd'hui {e.Aujourdhui}, demain {e.Demain}");
        return t.ToString();
    }
}

// Reprise sur la base de l'application. Simuler : lit, construit, compare, n'écrit rien. Exécuter : écrit en plus le modèle
// dans ses tables (rejouable tant que les droits ne sont pas administrés dans le web), puis compare les réponses
// d'aujourd'hui à celles du modèle RELU dans la base, pas à celui qui vient d'être construit en mémoire.
// forcer : écrit même si les droits sont administrés dans NetPrint, et même en position « Nouveau » (voir
// ModeleNouveauDb2.EcrireRepriseAsync : ce qui vient de l'ancien système est réécrit d'après lui).
// Interne au Noyau : elle ne contrôle aucun droit ; les écrans passent par AdministrationRepriseService
internal interface IRepriseDroits
{
    Task<RapportReprise> SimulerAsync(CancellationToken ct = default);

    Task<RapportReprise> ExecuterAsync(string auteur, bool forcer = false, CancellationToken ct = default);
}

internal sealed class RepriseDroitsService(LectureAncienSystemeDb2 lecture, CatalogueDroits catalogue, SourceDroitsAncienne aujourdhui,
    IEnumerable<NetPrint.Socle.Modules.DescriptionModule> modules, ModeleNouveauDb2 tables) : IRepriseDroits
{
    // Sociétés ouvertes « aujourd'hui » : toujours l'ancien système, quelle que soit la position de Droits:Modele
    private readonly IDroitsSocietes societes = new DroitsSocietesParSource(aujourdhui);

    public async Task<RapportReprise> SimulerAsync(CancellationToken ct = default)
    {
        var (ancien, reprise) = await ConstruireAsync(ct);
        return await RapportReprise.ComparerAsync(ancien, reprise, aujourdhui, societes, ct);
    }

    public async Task<RapportReprise> ExecuterAsync(string auteur, bool forcer = false, CancellationToken ct = default)
    {
        // Après la bascule, l'ancien système n'est plus tenu à jour : la reprise écraserait le modèle vivant (conception § 5.9).
        // Elle ne s'y écrit que forcée.
        // Même lecture de la position que l'état montré par l'écran (figée au démarrage)
        if (!forcer && tables.EnPositionNouveau)
            throw new NetPrint.Socle.RegleMetierException("La reprise ne s'écrit qu'en position « Ancien » de Droits:Modele : après la bascule, "
                                                         + "l'ancien système n'est plus la référence. Elle peut être forcée.");
        var (ancien, reprise) = await ConstruireAsync(ct);
        var bilan = await tables.EcrireRepriseAsync(reprise.Modele, auteur, forcer, ct);
        var relu = await tables.LireAsync(ct);
        var rapport = await RapportReprise.ComparerAsync(ancien, reprise with { Modele = relu }, aujourdhui, societes, ct);
        rapport.Ecriture = bilan;
        return rapport;
    }

    private async Task<(AncienSysteme Ancien, ResultatReprise Reprise)> ConstruireAsync(CancellationToken ct)
    {
        var ancien = await lecture.LireAsync(ct);
        // Programmes d'accès des modules pas encore convertis (les droits fins de leurs services ne sont pas connus ici)
        var encoreLus = modules.SelectMany(m => m.Programmes).ToHashSet(StringComparer.Ordinal);
        return (ancien, await RepriseDroits.ConstruireAsync(ancien, catalogue.Tous, encoreLus, ct));
    }
}