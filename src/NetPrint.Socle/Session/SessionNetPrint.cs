using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

namespace NetPrint.Socle.Session;

// Session NetPrint : profil, société, compte général et compte client de l'utilisateur, stockés dans le cookie chiffré « NetPrint.Session ».
// Avec une seule application, plus de cookie à partager entre applis ni de dossier de clés commun.
public static class SessionNetPrint
{
    public const string NomCookie = "NetPrint.Session";

    public const string ClaimSociete = "societe";
    public const string ClaimNomSociete = "nomSociete";
    public const string ClaimCompteGeneral = "compteGeneral";
    public const string ClaimCompteClient = "compteClient";
    // Poste de la session : « atelier » pour la tablette des sorties de fabrication (PosteAtelier), absent sinon
    public const string ClaimPoste = "poste";
    // Version de tablette choisie (PPG, STOCKSARTICLES…), sessions d'atelier seulement ; absente tant qu'aucune n'est choisie
    public const string ClaimVersionAtelier = "versionAtelier";

    // Connexion Entra ID : organisation et utilisateur Microsoft ; absents des sessions IBM i et atelier
    public const string ClaimTenant = "tid";
    public const string ClaimObjet = "oid";
    // Dernière vérification (ISO 8601 UTC) : PROPRIÉTÉ du cookie (AuthenticationProperties.Items), pas un claim. Le jeton
    // anti-falsification est lié à l'empreinte des claims (la session n'a ni « sub » ni NameIdentifier) : un claim réécrit
    // toutes les 15 minutes rendrait invalides les formulaires affichés avant (400 sur « Se déconnecter », Paramètres).
    public const string ProprieteVerifieLe = "netprint.verifieLe";

    public const int CompteGeneralParDefaut = 411000;

    // ---------- Lecture : User.Societe(), User.Profil()... ----------
    public static int Societe(this ClaimsPrincipal u) =>
        int.TryParse(u.FindFirstValue(ClaimSociete), out var s) ? s : 0;

    public static string Profil(this ClaimsPrincipal u) => u.Identity?.IsAuthenticated == true ? u.Identity.Name ?? "" : "";

    public static string NomSociete(this ClaimsPrincipal u) => u.FindFirstValue(ClaimNomSociete) ?? "";

    public static int CompteGeneral(this ClaimsPrincipal u) =>
        int.TryParse(u.FindFirstValue(ClaimCompteGeneral), out var c) ? c : 0;

    public static int CompteClient(this ClaimsPrincipal u) =>
        int.TryParse(u.FindFirstValue(ClaimCompteClient), out var c) ? c : 0;

    // Session ouverte par la connexion de l'atelier : n'a accès qu'aux sorties de fabrication (PosteAtelier, RestrictionAtelier)
    public static bool EstPosteAtelier(this ClaimsPrincipal u) =>
        u.Identity?.IsAuthenticated == true && u.FindFirstValue(ClaimPoste) == PosteAtelier.Valeur;

    // Version de tablette de la session d'atelier ; "" si aucune (choix à faire, ou session ouverte avant le 08/12/2026)
    public static string VersionAtelier(this ClaimsPrincipal u) => u.FindFirstValue(ClaimVersionAtelier) ?? "";

    // Identité Microsoft de la session ; null pour une session IBM i ou atelier (le nom d'affichage n'est pas conservé)
    public static IdentiteEntra? IdentiteEntraSession(this ClaimsPrincipal u)
    {
        var tenant = GuidsEntra.Normaliser(u.FindFirstValue(ClaimTenant));
        var objet = GuidsEntra.Normaliser(u.FindFirstValue(ClaimObjet));
        return tenant is null || objet is null ? null : new IdentiteEntra(tenant, objet, "");
    }

    public static UtilisateurConnecte Utilisateur(this ClaimsPrincipal u) =>
        u.Identity?.IsAuthenticated == true
            ? new UtilisateurConnecte(u.Profil(), u.Societe(), u.NomSociete(), u.CompteGeneral(), u.CompteClient())
            : UtilisateurConnecte.Anonyme;

    // ---------- Ouverture / fermeture ----------
    // atelier : session de la tablette (03/12/2026), limitée aux sorties de fabrication et sans déconnexion automatique
    // (cookie conservé un an, renouvelé à l'usage) ; un autre opérateur se connecte par « Changer d'opérateur ».
    // entra : session ouverte après une connexion Microsoft (claims tid, oid ; propriété verifieLe) ; null pour IBM i.
    // versionAtelier : version de tablette choisie (session d'atelier) ; null ou vide : aucune.
    public static Task OuvrirAsync(HttpContext http, UtilisateurConnecte u, bool resterConnecte, bool atelier = false,
        IdentiteEntra? entra = null, string? versionAtelier = null)
    {
        var compteGeneral = u.CompteGeneral > 0 ? u.CompteGeneral : CompteGeneralParDefaut;
        var identite = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, u.Profil),
            new Claim(ClaimSociete, u.Societe.ToString()),
            new Claim(ClaimNomSociete, u.NomSociete),
            new Claim(ClaimCompteGeneral, compteGeneral.ToString()),
            new Claim(ClaimCompteClient, Math.Max(0, u.CompteClient).ToString()),
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        if (atelier) identite.AddClaim(new Claim(ClaimPoste, PosteAtelier.Valeur));
        if (atelier && !string.IsNullOrEmpty(versionAtelier)) identite.AddClaim(new Claim(ClaimVersionAtelier, versionAtelier));
        if (entra is not null)
        {
            identite.AddClaim(new Claim(ClaimTenant, entra.Tenant));
            identite.AddClaim(new Claim(ClaimObjet, entra.Objet));
        }

        var proprietes = new AuthenticationProperties
        {
            // « Rester connecté » : cookie conservé 30 jours ; sinon il disparaît à la fermeture du navigateur
            IsPersistent = resterConnecte || atelier,
            ExpiresUtc = atelier ? DateTimeOffset.UtcNow.AddYears(1) : resterConnecte ? DateTimeOffset.UtcNow.AddDays(30) : null,
        };
        if (entra is not null) EcrireVerifieLe(proprietes, DateTimeOffset.UtcNow);
        return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identite), proprietes);
    }

    public static Task FermerAsync(HttpContext http) =>
        http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

    // ---------- Dernière vérification d'une session Entra (propriété du cookie) ----------
    // null : absente ou illisible (session ouverte avant le 07/12/2026, ou session IBM i)
    public static DateTimeOffset? LireVerifieLe(AuthenticationProperties? p) =>
        p is not null && p.Items.TryGetValue(ProprieteVerifieLe, out var texte)
        && DateTimeOffset.TryParse(texte, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;

    public static void EcrireVerifieLe(AuthenticationProperties p, DateTimeOffset le) =>
        p.Items[ProprieteVerifieLe] = le.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
}

// Utilisateur connecté, tel que les modules le voient (jamais modifiable depuis le navigateur).
// CompteClient : compte client (auxiliaire) par défaut, 0 = aucun ; modifiable dans « Paramètres ».
public sealed record UtilisateurConnecte(string Profil, int Societe, string NomSociete, int CompteGeneral, int CompteClient = 0)
{
    public static readonly UtilisateurConnecte Anonyme = new("", 0, "", 0);

    public bool EstConnecte => Profil != "" && Societe > 0;

    public string Initiales => Profil.Length >= 2 ? Profil[..2] : Profil;
}
