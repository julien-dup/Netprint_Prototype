using System.Diagnostics;
using System.Runtime.InteropServices;

// Mémoire du poste qui lance l'essai. L'essai du 15/11 s'est arrêté faute de mémoire sur ce poste : ce relevé dit si la
// mémoire part au démarrage des navigateurs (coût fixe par utilisateur) ou grossit avec le temps (pages qui enflent).
static class Memoire
{
    private const double Mo = 1024 * 1024;

    // ChromiumMo : navigateurs installés par Playwright (dossier ms-playwright) ; OutilMo : cet outil et son pilote Node
    public sealed record Releve(double ChromiumMo, int Processus, double OutilMo, double LibreMo);

    public static Releve Relever()
    {
        double chromium = 0, outil = Environment.WorkingSet;
        var processus = 0;
        var dossierNavigateurs = Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH") is { Length: > 1 } d ? d : "ms-playwright";
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try
                {
                    var nom = p.ProcessName;
                    var navigateur = nom.Contains("chrome", StringComparison.OrdinalIgnoreCase) || nom.Contains("headless", StringComparison.OrdinalIgnoreCase);
                    if (!navigateur && !nom.Equals("node", StringComparison.OrdinalIgnoreCase)) continue;
                    var chemin = p.MainModule?.FileName ?? "";
                    if (navigateur && chemin.Contains(dossierNavigateurs, StringComparison.OrdinalIgnoreCase)) { chromium += p.WorkingSet64; processus++; }
                    // Pilote de Playwright : le node.exe livré dans le dossier .playwright de l'outil
                    else if (!navigateur && chemin.Contains(".playwright", StringComparison.OrdinalIgnoreCase)) outil += p.WorkingSet64;
                }
                catch (Exception)
                {
                    // Processus terminé entre-temps, ou d'un autre compte : il n'est pas à nous
                }
            }
        return new(chromium / Mo, processus, outil / Mo, Libre() / Mo);
    }

    private static double Libre()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var etat = new EtatMemoire { Longueur = (uint)Marshal.SizeOf<EtatMemoire>() };
                return GlobalMemoryStatusEx(ref etat) ? etat.PhysiqueDisponible : 0;
            }
            // Linux : MemAvailable en ko
            var ligne = File.ReadLines("/proc/meminfo").FirstOrDefault(l => l.StartsWith("MemAvailable:", StringComparison.Ordinal));
            return ligne is null ? 0 : double.Parse(ligne.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) * 1024;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EtatMemoire
    {
        public uint Longueur, Charge;
        public ulong PhysiqueTotale, PhysiqueDisponible, PaginationTotale, PaginationDisponible, VirtuelleTotale, VirtuelleDisponible, VirtuelleEtendue;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref EtatMemoire etat);
}
