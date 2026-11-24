using System.Text;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using NetPrint.Socle.Documents;
using NetPrint.Web.Commun;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Export Excel des grilles (24/11/2026) : export.js lit la grille affichée et l'envoie en flux à ZoneExportExcel,
// qui fabrique le classeur, le fait télécharger et remet toujours la liste longue à l'affichage normal.
public sealed class ZoneExportExcelTests : ContexteEcran
{
    private sealed class FluxJs(string json) : IJSStreamReference
    {
        private readonly byte[] octets = Encoding.UTF8.GetBytes(json);
        public long Length => octets.Length;
        public ValueTask<Stream> OpenReadStreamAsync(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Stream>(new MemoryStream(octets));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private const string Factures =
        """{"titre":"Factures","colonnes":[{"entete":"N°","nombre":true},{"entete":"Client","nombre":false}],"lignes":[["12","DUPONT"],["13","MARTIN"]]}""";

    private Notifications Notifications => Services.GetRequiredService<Notifications>();

    [Fact]
    public async Task Exporter_telecharge_un_xlsx_nomme_d_apres_le_titre()
    {
        var zone = Render<ZoneExportExcel>();
        await zone.InvokeAsync(() => zone.Instance.Exporter(new FluxJs(Factures), null));

        var appel = JSInterop.VerifyInvoke("netprintTelecharger");
        Assert.Equal($"Factures {DateTime.Now:yyyy-MM-dd}.xlsx", appel.Arguments[0]);
        Assert.Equal(ExportExcel.TypeMime, appel.Arguments[1]);
        Assert.DoesNotContain(Notifications.Liste, n => n.Genre == "erreur");
    }

    [Fact]
    public async Task Exporter_signale_une_erreur_sans_lever()
    {
        var zone = Render<ZoneExportExcel>();
        await zone.InvokeAsync(() => zone.Instance.Exporter(new FluxJs("{pas du json"), null));

        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message.StartsWith("L'export Excel a échoué"));
        JSInterop.VerifyNotInvoke("netprintTelecharger");
    }

    [Fact]
    public async Task Exporter_revient_toujours_a_l_affichage_normal()
    {
        var liste = Render<LignesGrille<int>>(p => p
            .Add(x => x.Items, [.. Enumerable.Range(1, 500)])
            .Add(x => x.ChildContent, i => $"<tr class=\"ligne\"><td>{i}</td></tr>"));
        var id = liste.Find("tr[data-export-grille]").GetAttribute("data-export-grille");
        var zone = Render<ZoneExportExcel>();

        await zone.InvokeAsync(() => zone.Instance.Preparer(id));
        liste.WaitForAssertion(() => Assert.Equal(500, liste.FindAll("tr.ligne").Count));
        await zone.InvokeAsync(() => zone.Instance.Exporter(new FluxJs("{pas du json"), id));

        liste.WaitForAssertion(() => Assert.True(liste.FindAll("tr.ligne").Count < 500));
    }
}
