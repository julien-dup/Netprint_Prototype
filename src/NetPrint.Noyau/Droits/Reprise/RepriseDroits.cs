using NetPrint.Noyau.Droits.Nouveau;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits.Reprise;

// Ce que la reprise n'a pas pu reprendre telle quelle, ou a dû trancher : à lire par l'administrateur avant la bascule
public sealed record ConstatReprise(string Nature, string Sujet, string Detail);

public sealed record ResultatReprise(ModeleNouveau Modele, IReadOnlyList<ConstatReprise> Constats, IReadOnlyList<Droit> DroitsRepris);

// =====================================================================
// Reprise de l'ancien système vers le nouveau modèle (conception § 5.9), sans rien écrire : elle rend le modèle en mémoire.
// Rejouable : même photographie, même modèle. Elle reproduit ce que l'application répond aujourd'hui :
//   - un utilisateur par profil AI00F ; sur chaque société que « STEssss » ne lui interdit pas, une présence avec son code
//     (le profil) et son représentant (B000F) ;
//   - un service par groupe AI00F, ses droits calculés sur les lignes du groupe (un programme sans ligne donne tous ses
//     droits, sauf les droits à refus par défaut) ; les profils sans groupe vont dans un service « Sans groupe », qui a les
//     droits d'un profil sans aucune ligne ; tout le monde au niveau « membre » ;
//   - la ligne personnelle remplace celle du groupe : les exceptions sont la différence, en plus et en moins, entre la
//     réponse du profil et celle de son service, répétées sur chacune de ses sociétés (PRT000P1 n'a pas de société) ;
//   - portée : ILIMIT à « O » = « mes dossiers », sinon « tous les dossiers ». Un service est « à portefeuille » si la
//     majorité de ses membres est limitée ; la portée d'une présence n'est réglée que si elle diffère de celle que son
//     service lui donne par défaut (ainsi nommer quelqu'un chef de service lui ouvrira « tous les dossiers »).
// La traduction d'un droit vers l'ancien système est celle de SourceDroitsAncienne, appliquée ici à la photographie ; le
// rapport d'écarts, lui, relit l'ancien système par les lecteurs de l'application.
// Seuls les droits du catalogue sont repris : les interdictions sur des programmes que le service unique ne lit pas, les
// droits AUTO_* des tablettes et les connexions Microsoft ne le sont pas (constats).
// =====================================================================
public static class RepriseDroits
{
    public const string ServiceSansGroupe = "Sans groupe (reprise)";
    public const string InterdictionModuleAConvertir = "Interdiction non reprise : module du web à convertir";
    public const string InterdictionHorsWeb = "Interdiction non reprise : programme que le web ne lit pas";

    // programmesEncoreLus : programmes PRT000P1 que des modules du web pas encore convertis lisent en direct
    public static async Task<ResultatReprise> ConstruireAsync(AncienSysteme ancien, IReadOnlyList<Droit> catalogue,
        IReadOnlyCollection<string>? programmesEncoreLus = null, CancellationToken ct = default)
    {
        var modele = new ModeleNouveau();
        var constats = new List<ConstatReprise>();
        // Les droits AUTO_* (forme Atelier) ne se lisent pas encore : repris avec la conversion du module Atelier
        var droits = catalogue.Where(d => d.Ancien is not TraductionAncienne.Atelier).OrderBy(d => d.Code, StringComparer.Ordinal).ToList();
        foreach (var d in catalogue.Where(d => d.Ancien is TraductionAncienne.Atelier))
            constats.Add(new("Droit non repris", d.Code, "Droit AUTO_* des tablettes : repris avec la conversion du module Atelier."));

        // ---- Services : un par groupe, plus « Sans groupe » ----
        var services = new Dictionary<string, ServiceModele>(StringComparer.Ordinal);
        var droitsDuService = new Dictionary<int, HashSet<string>>();
        async Task<ServiceModele> ServiceAsync(string groupe)
        {
            if (services.TryGetValue(groupe, out var existant)) return existant;
            var service = new ServiceModele(services.Count + 1, groupe == "" ? ServiceSansGroupe : groupe, Origine: OrigineService(groupe));
            services[groupe] = service;
            var permis = await PermisAsync(ancien, droits, profil: "", groupe, ct);
            droitsDuService[service.Id] = permis;
            modele.DroitsDeService.AddRange(permis.Order(StringComparer.Ordinal).Select(code => new DroitDeService(service.Id, code)));
            return service;
        }

        // ---- Utilisateurs ----
        var presences = new List<(PresenceSociete Presence, int Service, bool Limite)>();
        foreach (var profil in ancien.Profils)
        {
            var utilisateur = new UtilisateurModele(modele.Utilisateurs.Count + 1, profil.Nom == "" ? profil.Profil : profil.Nom,
                Origine: OrigineUtilisateur(profil.Profil), Initiales: profil.Initiales, Fabricant: profil.Fabricant, Mel: profil.Mel,
                MelExterne: profil.MelExterne);
            modele.Utilisateurs.Add(utilisateur);
            var service = await ServiceAsync(profil.Groupe);
            var permis = await PermisAsync(ancien, droits, profil.Profil, profil.Groupe, ct);
            // Super-administrateur livré avec NetPrint (décision de David du 09/12/2026) : il administre les utilisateurs, les
            // services et les connexions sur TOUTES les sociétés du serveur, quoi que dise l'ancien système. La règle est dans
            // SourceDroitsNouvelle (il l'a même sans ces lignes) ; la reprise l'écrit aussi dans le modèle pour que les écrans
            // le montrent présent partout, avec ses droits.
            var administrateur = profil.Profil == ProfilAdministrateur;
            if (administrateur)
            {
                var donnes = DroitsAdministration.Where(code => droits.Any(d => d.Code == code) && permis.Add(code)).ToList();
                constats.Add(new("Administrateur livré", profil.Profil, "Présent sur toutes les sociétés du serveur, avec le droit d'administrer les utilisateurs, "
                    + "les services et les connexions" + (donnes.Count == 0 ? " (il l'avait déjà)." : $" (donné par la reprise : {string.Join(", ", donnes)}).")));
            }
            var enPlus = permis.Except(droitsDuService[service.Id]).Order(StringComparer.Ordinal).ToList();
            var enMoins = droitsDuService[service.Id].Except(permis).Order(StringComparer.Ordinal).ToList();

            var present = false;
            foreach (var societe in ancien.Societes)
            {
                // Société interdite : option Total de « STEssss » à « ** » (pas de ligne = autorisée)
                if (!administrateur && ancien.LigneSociete(societe.Numero, profil.Profil, profil.Groupe) is { } ste && ste.Interdit(1)) continue;

                present = true;
                var (representant, limite) = Representant(ancien, societe.Numero, profil.Profil, constats);
                presences.Add((new PresenceSociete(utilisateur.Id, societe.Numero, profil.Profil, representant), service.Id, limite));
                modele.Affectations.Add(new Affectation(utilisateur.Id, societe.Numero, service.Id));
                modele.Exceptions.AddRange(enPlus.Select(code => new ExceptionDroit(utilisateur.Id, societe.Numero, code, EnPlus: true)));
                modele.Exceptions.AddRange(enMoins.Select(code => new ExceptionDroit(utilisateur.Id, societe.Numero, code, EnPlus: false)));
            }
            if (!present)
                constats.Add(new("Utilisateur sans société", profil.Profil, "Toutes les sociétés lui sont interdites (STEssss) : aucun accès après la reprise."));
        }

        // Service « à portefeuille » si la majorité de ses membres (comptés par présence) est limitée à ses dossiers
        var aPortefeuille = presences.GroupBy(p => p.Service)
            .ToDictionary(g => g.Key, g => g.Count(p => p.Limite) * 2 > g.Count());
        modele.Services.AddRange(services.Values.OrderBy(s => s.Id).Select(s => s with { MembresLimites = aPortefeuille.GetValueOrDefault(s.Id) }));
        // Portée réglée seulement là où elle diffère de celle d'un simple membre de son service
        modele.Presences.AddRange(presences.Select(p => p.Presence with
        {
            Portee = p.Limite == aPortefeuille.GetValueOrDefault(p.Service) ? PorteeReglee.ParDefaut
                : p.Limite ? PorteeReglee.MesDossiers : PorteeReglee.TousLesDossiers,
        }));

        ProposerLesFusions(ancien, constats);
        ProposerLesRegroupements(modele, constats);
        ConstaterCeQuiNEstPasRepris(ancien, droits, programmesEncoreLus ?? [], constats);
        return new ResultatReprise(modele, constats, droits);
    }

    // Profil d'administration livré avec NetPrint, et les droits que la reprise lui donne partout
    public const string ProfilAdministrateur = Nouveau.SourceDroitsNouvelle.SuperAdministrateur;
    private static readonly string[] DroitsAdministration = [DroitsNoyau.Utilisateurs, DroitsNoyau.ConnexionsMicrosoft];

    public static string OrigineUtilisateur(string profil) => "AI00F:" + profil;
    public static string OrigineService(string groupe) => "AI00F:" + groupe;   // groupe vide : le service « Sans groupe »

    // Une même personne a souvent un profil par société (même nom, profils différents) : la reprise garde un utilisateur par
    // profil et propose la fusion, que l'administrateur décide (un utilisateur, un code par société : conception § 5.1)
    private static void ProposerLesFusions(AncienSysteme ancien, List<ConstatReprise> constats)
    {
        // Mots du nom sans accents, sans civilité ni mot d'une lettre, triés : « LEROUX Linda » = « Linda Leroux » = « Mme Léroux Linda »
        static string Cle(string nom) => string.Join(" ", SansAccents(nom).ToUpperInvariant()
            .Split([(' '), ('.'), (','), ('-'), ('\'')], StringSplitOptions.RemoveEmptyEntries)
            .Where(mot => mot.Length > 1 && mot is not ("MR" or "MME" or "MLLE" or "MONSIEUR" or "MADAME")).Order(StringComparer.Ordinal));
        static string SansAccents(string texte) => string.Concat(texte.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark));

        foreach (var memePersonne in ancien.Profils.Where(p => Cle(p.Nom).Contains(' ')).GroupBy(p => Cle(p.Nom))
                     .Where(g => g.Count() > 1).OrderBy(g => g.Key, StringComparer.Ordinal))
            constats.Add(new("Fusion proposée", string.Join(" + ", memePersonne.Select(p => p.Profil)),
                $"Même nom (« {memePersonne.First().Nom} ») : " + string.Join(", ", memePersonne.Select(p =>
                    $"{p.Profil} (société par défaut {p.SocieteParDefaut}" + (p.Groupe == "" ? "" : $", groupe {p.Groupe}") + ")")) + "."));
    }

    // Un groupe fourre-tout, ou l'absence de groupe, ne fait pas un service : la reprise signale, dans chaque service repris,
    // les membres qui ont exactement les mêmes exceptions (candidats à un service à eux)
    private static void ProposerLesRegroupements(ModeleNouveau modele, List<ConstatReprise> constats)
    {
        var codes = modele.Utilisateurs.ToDictionary(u => u.Id, u => u.Origine["AI00F:".Length..]);   // retrouvé par l'origine, pas par le rang
        var service = modele.Affectations.GroupBy(a => a.Utilisateur).ToDictionary(g => g.Key, g => g.First().Service);
        var signature = modele.Exceptions.GroupBy(e => e.Utilisateur).ToDictionary(g => g.Key,
            g => string.Join(", ", g.Select(e => (e.EnPlus ? "+" : "-") + e.Droit).Distinct().Order(StringComparer.Ordinal)));
        foreach (var groupe in signature.Where(s => service.ContainsKey(s.Key)).GroupBy(s => (Service: service[s.Key], Signature: s.Value))
                     .Where(g => g.Count() > 1).OrderBy(g => g.Key.Service).ThenBy(g => g.Key.Signature, StringComparer.Ordinal))
            constats.Add(new("Regroupement proposé", string.Join(", ", groupe.Select(s => codes[s.Key]).Order(StringComparer.Ordinal)),
                $"{groupe.Count()} membres du service « {modele.Services.First(s => s.Id == groupe.Key.Service).Nom} » ont les mêmes exceptions "
                + $"({groupe.Key.Signature}) : un service à eux les supprimerait."));
    }

    // Droits permis à (profil, groupe) d'après la photographie, par la traduction de chaque droit (SourceDroitsAncienne)
    private static async Task<HashSet<string>> PermisAsync(AncienSysteme ancien, IReadOnlyList<Droit> droits, string profil, string groupe, CancellationToken ct)
    {
        var source = new SourceDroitsAncienne(new ProgrammesDeLaPhotographie(ancien, groupe), new SansPortee());
        var permis = await source.PermisAsync(new UtilisateurConnecte(profil, 0, "", 0), droits, ct);
        return [.. permis];
    }

    // Représentant d'un profil sur une société et sa limitation (B000F). Plusieurs lignes aux réponses différentes : l'ancienne
    // lecture en prend une au hasard ; la reprise retient la plus restrictive et le signale.
    private static (int? Representant, bool Limite) Representant(AncienSysteme ancien, int societe, string profil, List<ConstatReprise> constats)
    {
        var lignes = ancien.Representants.Where(r => r.Societe == societe && r.Profil == profil).ToList();
        if (lignes.Count == 0) return (null, false);
        var reponses = lignes.Select(l => l.Limite ? $"limité au représentant {l.Representant}" : "tous les dossiers").Distinct().ToList();
        var retenue = lignes.FirstOrDefault(l => l.Limite) ?? lignes[0];
        if (reponses.Count > 1)
            constats.Add(new("Représentant à trancher", $"{profil}, société {societe}",
                $"{lignes.Count} lignes B000F ({string.Join(" ; ", reponses)}) : l'ancienne lecture en prend une au hasard ; retenu "
                + (retenue.Limite ? $"« mes dossiers », représentant {retenue.Representant}" : "« tous les dossiers »") + "."));
        else if (lignes.Select(l => l.Representant).Distinct().Count() > 1 && !retenue.Limite)
            constats.Add(new("Représentant à trancher", $"{profil}, société {societe}",
                $"{lignes.Count} représentants B000F non limités ({string.Join(", ", lignes.Select(l => l.Representant))}) : retenu {retenue.Representant}."));
        return (retenue.Representant, retenue.Limite);
    }

    private static void ConstaterCeQuiNEstPasRepris(AncienSysteme ancien, IReadOnlyList<Droit> droits, IReadOnlyCollection<string> programmesEncoreLus,
        List<ConstatReprise> constats)
    {
        var programmesRepris = droits.SelectMany(Programmes).ToHashSet(StringComparer.Ordinal);
        var profils = ancien.Profils.Select(p => p.Profil).ToHashSet(StringComparer.Ordinal);
        var groupes = ancien.Profils.Select(p => p.Groupe).Where(g => g != "").ToHashSet(StringComparer.Ordinal);
        var societes = ancien.Societes.Select(s => s.Numero).ToHashSet();

        // Interdictions sur des programmes hors catalogue : ceux que le web lit encore en direct (modules à convertir : leurs
        // droits ne sont PAS dans la comparaison) sont séparés de ceux qu'il ne lit pas (5250, WinDev)
        foreach (var parProgramme in ancien.Lignes
                     .Where(l => l.AUneInterdiction && !programmesRepris.Contains(l.Programme) && !l.Programme.StartsWith("STE", StringComparison.Ordinal))
                     .GroupBy(l => l.Programme).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var titulaires = string.Join(", ", parProgramme.Select(Titulaire).Distinct().Order(StringComparer.Ordinal));
            constats.Add(programmesEncoreLus.Contains(parProgramme.Key)
                ? new(InterdictionModuleAConvertir, parProgramme.Key, $"Lu en direct par un module du web pas encore converti, hors de la comparaison : {titulaires}.")
                : new(InterdictionHorsWeb, parProgramme.Key, $"Programme hors du catalogue des droits : {titulaires}."));
        }

        foreach (var l in ancien.Lignes.Where(l => l.Profil != "" && l.Groupe != ""))
            constats.Add(new("Ligne à profil et groupe", $"{l.Programme}, {l.Profil} / {l.Groupe}",
                l.Programme.StartsWith("STE", StringComparison.Ordinal)
                    ? "Ignorée, comme aujourd'hui : la ligne de société d'un profil se lit sans groupe."
                    : "Lue comme la ligne personnelle du profil ; les autres membres du groupe ne la reçoivent pas (règle standard)."));
        foreach (var p in ancien.Lignes.Where(l => l.Profil != "" && !profils.Contains(l.Profil)).Select(l => l.Profil).Distinct().Order(StringComparer.Ordinal))
            constats.Add(new("Profil absent d'AI00F", p, "Des lignes PRT000P1 le citent : non repris (il ne peut pas se connecter)."));
        foreach (var g in ancien.Lignes.Where(l => l.Profil == "" && l.Groupe != "" && !groupes.Contains(l.Groupe)).Select(l => l.Groupe).Distinct().Order(StringComparer.Ordinal))
            constats.Add(new("Groupe sans membre", g, "Des lignes PRT000P1 le citent, aucun profil AI00F n'en fait partie : non repris."));

        // Liens profil → représentant qui ne tombent sur aucun utilisateur ou aucune société : non repris, à ne pas perdre de vue
        foreach (var parProfil in ancien.Representants.Where(r => !profils.Contains(r.Profil) || !societes.Contains(r.Societe))
                     .GroupBy(r => r.Profil).OrderBy(g => g.Key, StringComparer.Ordinal))
            constats.Add(new("Lien B000F non repris", parProfil.Key,
                (profils.Contains(parProfil.Key) ? "Société absente d'AA0007" : "Profil absent d'AI00F") + " : "
                + string.Join(", ", parProfil.Select(r => $"société {r.Societe} représentant {r.Representant}" + (r.Limite ? " (limité)" : ""))) + "."));
    }

    private static string Titulaire(LigneDroitsAncienne l) => l.Profil != "" ? l.Profil : l.Groupe != "" ? $"groupe {l.Groupe}" : "(ligne sans profil ni groupe)";

    public static IEnumerable<string> Programmes(Droit droit) => droit.Ancien switch
    {
        TraductionAncienne.Option o => [o.Programme],
        TraductionAncienne.OptionEtTotal o => [o.Programme],
        TraductionAncienne.AucunTotal a => a.Programmes,
        TraductionAncienne.LigneExigee l => [l.Programme],
        _ => [],
    };

    // Lecture des lignes dans la photographie, avec la règle standard ; le groupe est fixé par l'appelant (profil vide =
    // lignes du groupe seules, pour calculer les droits d'un service)
    private sealed class ProgrammesDeLaPhotographie(AncienSysteme ancien, string groupe) : IDroitsProgrammes
    {
        public async Task<OptionsProgramme> LireAsync(string programme, string profil, CancellationToken ct = default) =>
            await LireExplicitesAsync(programme, profil, ct) ?? OptionsProgramme.Aucune;

        public Task<OptionsProgramme?> LireExplicitesAsync(string programme, string profil, CancellationToken ct = default) =>
            Task.FromResult(ancien.Ligne(programme, profil, groupe) is { } l ? new OptionsProgramme(l.Options) : null);
    }

    // La portée se reprend à part (B000F, par société) : jamais demandée ici
    private sealed class SansPortee : IPorteeAncienne
    {
        public Task<Portee> LireAsync(int societe, string profil, CancellationToken ct) =>
            throw new InvalidOperationException("La portée n'est pas lue par la traduction des droits.");
    }
}
