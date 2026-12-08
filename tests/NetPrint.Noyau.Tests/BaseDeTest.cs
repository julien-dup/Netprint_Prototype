using Microsoft.Extensions.Configuration;

namespace NetPrint.Noyau.Tests;

// Accès à la base DB2 de test (NP11F de l'AS400 de test). Chaîne : user secrets de NetPrint.Web (ConnectionStrings:Db2)
// ou variable ConnectionStrings__Db2. Sans chaîne, les tests d'écriture sont ignorés.
public static class BaseDeTest
{
    public static IConfiguration Configuration { get; } = new ConfigurationBuilder()
        .AddUserSecrets("7f179701-3678-4b3f-b705-60054599b14e")   // UserSecretsId de NetPrint.Web
        .AddEnvironmentVariables()
        .Build();

    public static bool Disponible => !string.IsNullOrWhiteSpace(Configuration.GetConnectionString("Db2"));
}

// Tests qui écrivent dans NP11F (données d'essai seulement) : lancés à la demande
public sealed class FactDb2EcritureAttribute : FactAttribute
{
    public FactDb2EcritureAttribute()
    {
        if (!BaseDeTest.Disponible) Skip = "Pas de connexion DB2 de test (ConnectionStrings:Db2) sur ce poste.";
        else if (Environment.GetEnvironmentVariable("NETPRINT_TESTS_ECRITURE") != "1")
            Skip = "Test d'écriture dans NP11F : lancer avec NETPRINT_TESTS_ECRITURE=1.";
    }
}
// Tests qui lisent NP11F (sans rien écrire) : ignorés sans connexion DB2 de test
public sealed class FactDb2Attribute : FactAttribute
{
    public FactDb2Attribute()
    {
        if (!BaseDeTest.Disponible) Skip = "Pas de connexion DB2 de test (ConnectionStrings:Db2) sur ce poste.";
    }
}
