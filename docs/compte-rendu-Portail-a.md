# Compte rendu — lot Portail-a (accueil par domaine, bandeau « Modules ouverts ») — 06/11/2026

Décisions de Julien (06/11) : domaine déclaré **par chaque module** dans sa `DescriptionModule` ; menu utilisateur groupé comme l'accueil ; actions rapides sur les cartes essayées puis **retirées** ; bandeau vertical à gauche = **modules ouverts** (pas les fiches), **sur tous les écrans**, repliable, mémoire de **session**.

## Fait
- Socle `DescriptionModule` : paramètre facultatif `Domaine` (bande de l'accueil / groupe du menu).
- Socle `DomainesModule` : constantes `Ventes`, `Logistique`, `Facturation`, `Autres` ; `Regrouper(modules)` → `GroupeModules` dans l'ordre du flux, autres domaines ensuite, « Autres » (module sans domaine) en dernier ; modules par `Ordre` puis nom.
- `Ordre` renuméroté dans l'ordre du flux : Devis 1, Commandes clients 2, Livraisons à effectuer 3, Ordres de préparation 4, Pré-BL palettes 5, Bons de livraison 6, Facturation automatique 7, Factures 8, Comptabilisation 9.
- `Accueil.razor` : une bande titrée par domaine, cartes inchangées ; applications externes dans une bande « Autres applications ».
- `MainLayout.razor` : menu ▾ groupé (titres `li.titre-groupe`, entrées `li.dans-groupe`).
- Bandeau « Modules ouverts » : entrée « 🏠 Accueil » permanente en tête (sans « × », surlignée sur l'accueil) ; Socle `ModulesOuverts` (scoped = circuit, enregistré dans `Program.cs`) : 10 modules au plus, dans l'ordre d'ouverture, avec la dernière adresse vue dans chacun (un clic y revient) ; au-delà, le moins récemment utilisé sort ; « × » au survol retire un module ; « « / » » replie le bandeau (icônes seules). Alimenté par `MainLayout.TrouverModule` à chaque navigation (sur le fil du composant). Mise en page : `.ecran-corps` (bandeau + `.ecran-principal` qui contient `@Body`).
- `app.css` : `.bande-accueil`, `.titre-bande`, styles du menu groupé, `.ecran-corps`, `.ecran-principal`, `.bandeau-*`.
- Tests : `tests/NetPrint.Socle.Tests/DomainesModuleTests.cs` (ordre des bandes ; `ModulesOuvertsTests` : ordre, dernière adresse, retrait, maximum).

## À vérifier par Julien
- `dotnet build`, `dotnet test` ; accueil en trois bandes ; bandeau : ouvrir Devis puis BL, revenir sur Devis par le bandeau (liste conservée), repli, « × ». Vérifier qu'aucun écran ne déborde en largeur (bandeau de 190 px).

## Suite (Portail-b)
- Recherche unique en haut (n° de devis, commande / dossier, BL, facture ou nom de client).
