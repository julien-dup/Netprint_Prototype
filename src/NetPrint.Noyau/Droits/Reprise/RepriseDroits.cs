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
//     (le profil), son représentant et sa portée (B000F : ILIMIT à « O » = « mes dossiers », sinon « tous les dossiers ») ;
//   - un service par groupe AI00F, ses droits calculés sur les lignes du groupe (un programme sans ligne donne tous ses
//     droits, sauf les droits à refus par défaut) ; les profils sans groupe vont dans un service « Sans groupe », qui a les
//     droits d'un profil sans aucune ligne ; tout le monde au niveau « membre » ;
//   - la ligne personnelle remplace celle du groupe : les exceptions sont la différence, en plus et en moins, entre la
//     réponse du profil et celle de son service, répétées sur chacune de ses sociétés (PRT000P1 n'a pas de société).
// Seuls les droits du catalogue sont repris : les interdictions sur des programmes que le web ne lit pas encore par le
// service unique, les droits AUTO_* des tablettes et les connexions Microsoft ne le sont pas (constats).
// =====================================================================
public static class RepriseDroits
{
    public const string ServiceSansGroupe = "Sans groupe (reprise)";

    public static async Task<ResultatReprise> ConstruireAsync(AncienSysteme ancien, IReadOnlyList<Droit> catalogue, CancellationToken ct = default)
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
            var service = new ServiceModele(services.Count + 1, groupe == "" ? ServiceSansGroupe : groupe,
                Origine: groupe == "" ? "profils AI00F sans groupe" : $"groupe AI00F {groupe}");
            services[groupe] = service;
            var permis = await PermisAsync(ancien, droits, profil: "", groupe, ct);
            droitsDuService[service.Id] = permis;
            modele.DroitsDeService.AddRange(permis.Order(StringComparer.Ordinal).Select(code => new DroitDeService(service.Id, code)));
            return service;
        }

        // ---- Utilisateurs ----
        var membresLimites = new Dictionary<int, (int Limites, int Membres)>();
        foreach (var profil in ancien.Profils)
        {
            var utilisateur = new UtilisateurModele(modele.Utilisateurs.Count + 1, profil.Nom == "" ? profil.Profil : profil.Nom);
            modele.Utilisateurs.Add(utilisateur);
            var service = await ServiceAsync(profil.Groupe);
            var permis = await PermisAsync(ancien, droits, profil.Profil, profil.Groupe, ct);
            var enPlus = permis.Except(droitsDuService[service.Id]).Order(StringComparer.Ordinal).ToList();
            var enMoins = droitsDuService[service.Id].Except(permis).Order(StringComparer.Ordinal).ToList();

            var limite = false;
            foreach (var societe in ancien.Societes)
            {
                // Société interdite : option Total de « STEssss » à « ** » (pas de ligne = autorisée)
                if (ancien.Ligne(AncienSysteme.ProgrammeSociete(societe.Numero), profil.Profil, profil.Groupe) is { } ste && ste.Interdit(1)) continue;

                var (representant, portee) = PorteeReprise(ancien, societe.Numero, profil.Profil, constats);
                limite |= portee == PorteeReglee.MesDossiers;
                modele.Presences.Add(new PresenceSociete(utilisateur.Id, societe.Numero, profil.Profil, representant, portee));
                modele.Affectations.Add(new Affectation(utilisateur.Id, societe.Numero, service.Id));
                modele.Exceptions.AddRange(enPlus.Select(code => new ExceptionDroit(utilisateur.Id, societe.Numero, code, EnPlus: true)));
                modele.Exceptions.AddRange(enMoins.Select(code => new ExceptionDroit(utilisateur.Id, societe.Numero, code, EnPlus: false)));
            }
            if (!modele.Presences.Any(p => p.Utilisateur == utilisateur.Id))
                constats.Add(new("Utilisateur sans société", profil.Profil, "Toutes les sociétés lui sont interdites (STEssss) : aucun accès après la reprise."));
            var compte = membresLimites.GetValueOrDefault(service.Id);
            membresLimites[service.Id] = (compte.Limites + (limite ? 1 : 0), compte.Membres + 1);
        }

        // Service « à portefeuille » si la majorité de ses membres est limitée à ses dossiers (sans effet tant que la portée
        // de chaque présence est réglée, ce que fait la reprise : sert aux futurs membres)
        modele.Services.AddRange(services.Values.OrderBy(s => s.Id)
            .Select(s => s with { MembresLimites = membresLimites.TryGetValue(s.Id, out var c) && c.Limites * 2 > c.Membres }));

        ConstaterCeQuiNEstPasRepris(ancien, droits, constats);
        return new ResultatReprise(modele, constats, droits);
    }

    // Droits permis à (profil, groupe) d'après la photographie, par la traduction de chaque droit (SourceDroitsAncienne)
    private static async Task<HashSet<string>> PermisAsync(AncienSysteme ancien, IReadOnlyList<Droit> droits, string profil, string groupe, CancellationToken ct)
    {
        var source = new SourceDroitsAncienne(new ProgrammesDeLaPhotographie(ancien, groupe), new SansPortee());
        var permis = await source.PermisAsync(new UtilisateurConnecte(profil, 0, "", 0), droits, ct);
        return [.. permis];
    }

    // Représentant et portée d'un profil sur une société (B000F). Plusieurs lignes aux réponses différentes : l'ancienne
    // lecture en prend une au hasard ; la reprise retient la plus restrictive et le signale.
    private static (int? Representant, PorteeReglee Portee) PorteeReprise(AncienSysteme ancien, int societe, string profil, List<ConstatReprise> constats)
    {
        var lignes = ancien.Representants.Where(r => r.Societe == societe && r.Profil == profil).ToList();
        if (lignes.Count == 0) return (null, PorteeReglee.TousLesDossiers);
        var reponses = lignes.Select(l => l.Limite ? $"limité au représentant {l.Representant}" : "tous les dossiers").Distinct().ToList();
        var retenue = lignes.FirstOrDefault(l => l.Limite) ?? lignes[0];
        if (reponses.Count > 1)
            constats.Add(new("Représentant à trancher", $"{profil}, société {societe}",
                $"{lignes.Count} lignes B000F ({string.Join(" ; ", reponses)}) : l'ancienne lecture en prend une au hasard ; retenu "
                + (retenue.Limite ? $"« mes dossiers », représentant {retenue.Representant}" : "« tous les dossiers »") + "."));
        else if (lignes.Select(l => l.Representant).Distinct().Count() > 1 && !retenue.Limite)
            constats.Add(new("Représentant à trancher", $"{profil}, société {societe}",
                $"{lignes.Count} représentants B000F non limités ({string.Join(", ", lignes.Select(l => l.Representant))}) : retenu {retenue.Representant}."));
        return (retenue.Representant, retenue.Limite ? PorteeReglee.MesDossiers : PorteeReglee.TousLesDossiers);
    }

    private static void ConstaterCeQuiNEstPasRepris(AncienSysteme ancien, IReadOnlyList<Droit> droits, List<ConstatReprise> constats)
    {
        var programmesRepris = droits.SelectMany(Programmes).ToHashSet(StringComparer.Ordinal);
        var profils = ancien.Profils.Select(p => p.Profil).ToHashSet(StringComparer.Ordinal);
        var groupes = ancien.Profils.Select(p => p.Groupe).Where(g => g != "").ToHashSet(StringComparer.Ordinal);

        // Interdictions sur des programmes hors catalogue (modules pas encore convertis, programmes 5250 ou WinDev)
        foreach (var parProgramme in ancien.Lignes
                     .Where(l => l.AUneInterdiction && !programmesRepris.Contains(l.Programme) && !l.Programme.StartsWith("STE", StringComparison.Ordinal))
                     .GroupBy(l => l.Programme).OrderBy(g => g.Key, StringComparer.Ordinal))
            constats.Add(new("Interdiction non reprise", parProgramme.Key,
                "Programme hors du catalogue des droits : " + string.Join(", ", parProgramme.Select(Titulaire).Distinct().Order(StringComparer.Ordinal)) + "."));

        foreach (var l in ancien.Lignes.Where(l => l.Profil != "" && l.Groupe != ""))
            constats.Add(new("Ligne à profil et groupe", $"{l.Programme}, {l.Profil} / {l.Groupe}",
                "Lue comme la ligne personnelle du profil ; les autres membres du groupe ne la reçoivent pas (règle standard)."));
        foreach (var p in ancien.Lignes.Where(l => l.Profil != "" && !profils.Contains(l.Profil)).Select(l => l.Profil).Distinct().Order(StringComparer.Ordinal))
            constats.Add(new("Profil absent d'AI00F", p, "Des lignes PRT000P1 le citent : non repris (il ne peut pas se connecter)."));
        foreach (var g in ancien.Lignes.Where(l => l.Profil == "" && l.Groupe != "" && !groupes.Contains(l.Groupe)).Select(l => l.Groupe).Distinct().Order(StringComparer.Ordinal))
            constats.Add(new("Groupe sans membre", g, "Des lignes PRT000P1 le citent, aucun profil AI00F n'en fait partie : non repris."));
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
