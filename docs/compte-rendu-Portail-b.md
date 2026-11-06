# Compte rendu — lot Portail-b (recherche unique en haut) — 06/11/2026

Décisions de Julien (06/11) : un **nombre est cherché partout** (devis, dossier / commande, BL, facture) : une seule fiche → ouverte directement, sinon liste des correspondances ; un **texte** liste les **clients** correspondants, avec pour chacun des liens vers les listes des modules filtrées sur lui.

## Fait
- Socle `Modules/RechercheGlobale.cs` : contrat `IRechercheModule` (`RechercherNumeroAsync`, `LiensClient`), `Correspondance`, `LienClient` ; `SaisieRecherche.Analyser` (« 12345 », « 68916/9 », « 12345-1 » → numéro = chiffres de tête, 1 à 9 chiffres ; sinon nom, 2 caractères au moins) ; `RechercheGlobale.Trier` (ordre du flux, puis le plus récent), `OuvertureDirecte`, `UrlPage`, `UrlListeClient`.
- Un fournisseur par module, dans `Services/` (mêmes services de consultation que les listes, donc mêmes droits) :
  - Ventes `RechercheVentes` : devis (`CriteresDevis.Numero`, toutes versions / hypothèses, représentant imposé) et commandes (`CriteresCommandes.Numero`, soldées comprises, représentant imposé) ;
  - Logistique `RechercheLogistique` : BL (`CriteresBl.NumeroBl`, un résultat par BL : client, dossiers, ville) ;
  - Facturation `RechercheFacturation` : factures et avoirs (`CriteresFactures.Numero`, un résultat par date).
  - Enregistrés par `services.AddScoped<IRechercheModule, …>()` dans `AddModuleVentes` / `AddModuleLogistique` / `AddModuleFacturation`.
- Barre d'application (`MainLayout.razor`) : zone « 🔍 N° de devis, commande, BL, facture ou nom de client » (connecté seulement), Entrée → `/recherche?q=…`.
- Page `NetPrint.Web/Composants/Pages/Recherche.razor` : nombre → modules interrogés l'un après l'autre (un module en erreur n'empêche pas les autres, message « Recherche incomplète ») ; une seule fiche → `NavigateTo(replace: true)` ; nom → liste de choix « Client » du Noyau (nom, mot directeur, ville, téléphone, CP ; 50 clients au plus affichés, clients fermés en rouge) et liens Devis, Commandes, Bons de livraison, Factures.
- Listes ouvertes sur un client par `?gen=…&cli=…` (critères remis à blanc comme la gomme, puis recherche lancée ; l'adresse est aussitôt remplacée par celle de la liste sans paramètre, pour que le bandeau « Modules ouverts » ne relance pas la recherche) : `ConsultationDevis` (filtres par défaut de l'utilisateur, représentant imposé), `ListeCommandes` (« avec les soldées » par défaut, représentant imposé), `ListeBl`, `ListeFactures` (**client facturé** ; le donneur d'ordre reste à saisir dans la liste).
- `app.css` : `.recherche-appli` (barre), `.page-recherche`, `.resultat-recherche`, `.client-recherche`, `.liens-client`.
- Tests : `tests/NetPrint.Socle.Tests/RechercheGlobaleTests.cs` (analyse de la saisie, tri, ouverture directe, adresses).

## Limites
- Le numéro de client (compte auxiliaire) n'est pas cherché par un nombre (seulement par le texte, via le nom).
- « 68916/9 » cherche le n° 68916 partout (la clé n'est pas filtrée).
- Prospects non cherchés (devis de prospect : par la liste des devis).
- Devis : si l'utilisateur a « Devis types » comme filtre par défaut, la liste ouverte sur un client affiche le refus « Le client ne doit pas être renseigné pour les devis types ».

## À vérifier par Julien
- `dotnet build`, `dotnet test` ; saisir un n° de devis seul (fiche ouverte), un n° présent dans deux modules (liste), un nom de client (liens vers les quatre listes, liste lancée sur ce client), revenir par le bandeau.
