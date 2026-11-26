using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Tour des écrans du menu (l'écran d'entrée de chaque module de l'accueil ; un module nouveau est couvert dès qu'il est
// déclaré) : chacun s'ouvre sans erreur et respecte la charte (pas de barre horizontale, rien chargé à l'ouverture, pas de
// alert/confirm). Les fiches et fenêtres demandent leurs propres parcours.
[Collection(CollectionNavigateur.Nom)]
public class EcransTests(Navigateur navigateur)
{
    // Écrans qui chargent des données à l'ouverture par décision, et pourquoi
    private static readonly Dictionary<string, string> ChargesALOuverture = new()
    {
        ["/ventes/devis"] = "devis de l'utilisateur connecté à la première ouverture de la session (remarque de Julien du 23/11)",
    };

    [FactParcours]
    public async Task Chaque_ecran_du_menu_s_ouvre_sans_erreur_et_respecte_la_charte()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        var modules = await ecran.ModulesDuMenuAsync();
        Assert.NotEmpty(modules);

        var defauts = new List<string>();
        foreach (var (nom, chemin) in modules)
        {
            ecran.ViderIncidents();
            try
            {
                await ecran.AllerAsync(chemin);
            }
            catch (TimeoutException)
            {
                defauts.Add($"{nom} ({chemin}) : écran non stabilisé en 30 s");
                continue;
            }
            catch (PlaywrightException ex)
            {
                // Rechargement complet pendant la navigation (session perdue, forceLoad…)
                defauts.Add($"{nom} ({chemin}) : {ex.Message.Split('\n')[0]}");
                continue;
            }
            defauts.AddRange((await ecran.DefautsAsync())
                .Where(d => !(d.Contains("chargée(s) à l'ouverture") && ChargesALOuverture.ContainsKey(chemin)))
                .Select(d => $"{nom} ({chemin}) : {d}"));
        }
        Assert.True(defauts.Count == 0, $"{defauts.Count} défaut(s) sur {modules.Count} écrans :\n" + string.Join('\n', defauts));
    }

    // Les contrôles voient un vrai écart : bloc qui réaffiche sa barre horizontale (scrollbar-width : interdit par la règle du
    // 23/11 ; dans Chrome et Edge, il fait aussi ignorer le ::-webkit-scrollbar qui la masquait), alert()
    [FactParcours]
    public async Task Les_controles_de_la_charte_voient_un_ecart()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("");
        await ecran.AgirAsync(() => ecran.Page.EvaluateAsync("""
            () => {
                const bloc = document.createElement('div');
                bloc.id = 'essai-barre';
                bloc.setAttribute('style', 'overflow-x: auto; width: 300px; scrollbar-width: thin');
                bloc.innerHTML = '<div style="width: 3000px; height: 30px"></div>';
                document.body.appendChild(bloc);
            }
            """));
        await ecran.Page.EvaluateAsync("() => setTimeout(() => alert('essai'), 0)");
        await ecran.Page.WaitForTimeoutAsync(300);

        var defauts = await ecran.DefautsAsync();
        Assert.Contains(defauts, d => d.Contains("barre de défilement horizontale : div#essai-barre"));
        Assert.Contains(defauts, d => d.Contains("boîte « alert »"));
    }
}
