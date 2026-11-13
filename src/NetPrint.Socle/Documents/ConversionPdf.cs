using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Configuration;

namespace NetPrint.Socle.Documents;

// =====================================================================
// Conversion d'un document Word (.docx) en PDF, côté serveur. QuestPDF ne lit pas le .docx : la conversion est confiée
// à un logiciel installé sur la machine, choisi par la configuration Documents:ConvertisseurPdf :
//   - « Word »        : Microsoft Word piloté en COM (poste de développement ; rendu identique à Word). Microsoft
//                       déconseille Word sur un serveur : ne pas l'utiliser sur la VM de recette ni en production ;
//   - « LibreOffice » : soffice sans interface (serveur), chemin dans Documents:LibreOffice ; à défaut, dossier
//                       d'installation standard (Program Files\LibreOffice\program\soffice.exe), puis soffice du PATH.
// Une conversion à la fois (Word comme LibreOffice gèrent mal les instances simultanées).
// =====================================================================
public interface IConvertisseurPdf
{
    Task<byte[]> DocxVersPdfAsync(byte[] docx, CancellationToken ct = default);
}

public sealed class ConvertisseurPdf(IConfiguration config) : IConvertisseurPdf
{
    private static readonly SemaphoreSlim UneALaFois = new(1, 1);

    public async Task<byte[]> DocxVersPdfAsync(byte[] docx, CancellationToken ct = default)
    {
        var moteur = (config["Documents:ConvertisseurPdf"] ?? "LibreOffice").Trim();
        var dossier = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "NetPrintPdf", Guid.NewGuid().ToString("N"))).FullName;
        await UneALaFois.WaitAsync(ct);
        try
        {
            var source = Path.Combine(dossier, "document.docx");
            await File.WriteAllBytesAsync(source, docx, ct);
            var pdf = Path.Combine(dossier, "document.pdf");
            if (moteur.Equals("Word", StringComparison.OrdinalIgnoreCase)) await Task.Run(() => ParWord(source, pdf), ct);
            else await ParLibreOfficeAsync(source, dossier, ct);
            return File.Exists(pdf)
                ? await File.ReadAllBytesAsync(pdf, ct)
                : throw new InvalidOperationException($"La conversion du document en PDF ({moteur}) n'a produit aucun fichier.");
        }
        finally
        {
            UneALaFois.Release();
            try { Directory.Delete(dossier, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // Word en liaison tardive : ouvert, exporté en PDF (wdExportFormatPDF = 17), refermé à chaque conversion
    private static void ParWord(string source, string pdf)
    {
        var type = Type.GetTypeFromProgID("Word.Application")
            ?? throw new InvalidOperationException("Word n'est pas installé sur cette machine (Documents:ConvertisseurPdf = Word).");
        dynamic word = Activator.CreateInstance(type)!;
        try
        {
            word.Visible = false;
            word.DisplayAlerts = 0;
            dynamic doc = word.Documents.Open(source, false, true, false);
            try { doc.ExportAsFixedFormat(pdf, 17); }
            finally { doc.Close(0); }
        }
        finally
        {
            try { word.Quit(0); } catch (Exception) { /* Word déjà fermé */ }
        }
    }

    // LibreOffice sans interface ; profil utilisateur propre à la conversion (pas de conflit avec une session ouverte)
    private async Task ParLibreOfficeAsync(string source, string dossier, CancellationToken ct)
    {
        var soffice = config["Documents:LibreOffice"] is { Length: > 0 } c ? c : SofficeParDefaut();
        var profil = new Uri(Path.Combine(dossier, "profil")).AbsoluteUri;
        var demarrage = new ProcessStartInfo(soffice)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in new[] { "--headless", "--norestore", $"-env:UserInstallation={profil}", "--convert-to", "pdf", "--outdir", dossier, source })
            demarrage.ArgumentList.Add(a);
        Process? lance;
        try { lance = Process.Start(demarrage); }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException(
                $"LibreOffice introuvable ou non exécutable ({soffice}) : renseigner Documents:LibreOffice. {ex.Message}", ex);
        }
        using var processus = lance
            ?? throw new InvalidOperationException($"LibreOffice introuvable ({soffice}) : renseigner Documents:LibreOffice.");
        using var delai = CancellationTokenSource.CreateLinkedTokenSource(ct);
        delai.CancelAfter(TimeSpan.FromMinutes(2));
        try { await processus.WaitForExitAsync(delai.Token); }
        catch (OperationCanceledException)
        {
            processus.Kill(entireProcessTree: true);
            throw new InvalidOperationException("La conversion PDF par LibreOffice a dépassé 2 minutes.");
        }
        if (processus.ExitCode != 0)
            throw new InvalidOperationException($"LibreOffice a échoué ({processus.ExitCode}) : {await processus.StandardError.ReadToEndAsync(ct)}");
    }

    // Installation standard de LibreOffice sous Windows (64 puis 32 bits) ; sinon soffice doit être dans le PATH
    private static string SofficeParDefaut()
    {
        foreach (var racine in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var chemin = Path.Combine(Environment.GetFolderPath(racine), "LibreOffice", "program", "soffice.exe");
            if (File.Exists(chemin)) return chemin;
        }
        return "soffice";
    }
}
