# Atelier « Produits finis » — lot T1 : déclaration de fabrication

Fonction 1 du menu (droit `AUTO_DECLARATION_FAB`), écrans FEN_DeclarationFab1 et 2 de ProduitsFinisPPG, règles de
`GRAGenereSortieFab` et `PPGcontroleSSCC` (type `MES`) du contrôleur PHP `ArticlesControllerGRAPPG` (rest_netprint).
Analyse générale : [analyse-produits-finis-ppg.md](analyse-produits-finis-ppg.md) § 4 ; socle : [analyse-T0.md](analyse-T0.md).

## 1. Parcours de la tablette

Adresse : `/atelier/produits-finis/declaration` (écran `PageDeclarationFab`).

1. **Scan** de l'unité (Entrée de la douchette = Suivant). Contrôle par le serveur (`POST /api/atelier/controle`, type `MES`) :
   unité existante, non épuisée (quantité ≠ 0), **déclarée** (statut 0) ; sinon le message du serveur, curseur remis dans la zone.
2. **Unité** : SSCC, référence / indice, désignation, réf. imprimé, client, OF, emplacement, quantité ; interrupteur
   **« À solder »** ; boutons Annuler et **Valider**.
3. **Valider** (`POST /api/atelier/declaration`) → compte rendu (« Unité … déclarée : OF, article, quantité, n° de sortie,
   article soldé ») et retour au scan, zone vidée. Refus (unité déclarée entre-temps, OF verrouillé…) : message et retour au scan.

Une unité par déclaration, comme le terminal. L'API accepte plusieurs unités d'un même article d'un même OF (le PHP le
permettait), pour un écran de scan multiple éventuel.

## 2. Règles serveur (`AtelierService.DeclarerFabricationAsync`, `AtelierDb2.Declaration.cs`, `ReglesDeclaration`)

Contrôles avant écriture : droit `AUTO_DECLARATION_FAB` relu dans `USERS_TAB` ; mêmes contrôles que le scan (type `MES`) ;
toutes les unités du **même OF et du même article / indice**, rattachées à un OF ; paramètres de la société présents
(`ATELIER / DEPOTPRINCIPAL`, `TYPESTOCKPF`).

Écritures, en **une transaction**, sous le verrou PRTLCK `DOSSIER` de l'OF (clé `{société:0000}{OF:00000}{clé}`, profil =
login en majuscules, 10 caractères) :

| Fichier | Écriture |
|---|---|
| PROD_ENTITE | unités relues avec verrou exclusif : toujours au statut 0 ; **quantité = somme de `QUANTITE_EX`** (pas celle du terminal) ; puis statut 1, `DATE_HEURE_FABRICATION`, `OPERATEUR_FABRICATION` = login, `DEPOT` = dépôt principal, `EMPLACEMENT` = `EMPLMS`, `NUMERO_LIGNE_FABRICATION` = n° de sortie |
| AB0020 | dernière ligne de l'article / indice sur l'OF (comme le PHP), verrouillée ; `LAQTEF` += quantité ; `LASOLD = 'O'` si « À solder » ou si le lancé (`LAQTEC`) est atteint |
| DOS010 | n° = max(`SFNFAB`) + 1 lu dans la transaction ; `SFQTEF` = quantité, `SFTYPD` = D (à solder) / P, `SFNBUC` = nombre d'unités, article / indice, commande servie, `SFDEP` / `SFEMP` = dépôt principal / `EMPLMS` |
| A700F | entrée `MS` / `E`, type de stock `TYPESTOCKPF`, lot = OF + clé, `MVOBS` = 1re unité, `MVPRO` = `TABCAB` (comme le PHP), `MVLIGB` = n° de sortie, `MVPUUS` valorisé (§ 3) |
| SPF010 | `ADTFAB`, `ADRDOS`, `ADRCLE` (dernière fabrication) si la date est plus récente — **ajout** (DOS600 le fait, le PHP GRAPPG non) |
| AB001 | `CCQTEF` recalculé (sorties des articles stockés) — **ajout**, comme les sorties de fabrication du PC |
| SYN100 | action `SF` si l'OF est synchronisé (`CCOP11 = 'O'`) |

Après la validation (hors transaction, n'annule rien) : **STOREVNAV** (recalcul du stock : société, type de stock, dépôt
principal, article, indice) ; échec → avertissement affiché et journalisé.

## 3. Valorisation (`MVPUUS`, `AA0007.SOP20`)

| SOP20 | Prix |
|---|---|
| 3 | prix de revient de l'article (`APRVT`) |
| 4 | `DNPUS` de la 1re ligne de la commande servie × coefficient de l'unité de l'article / coefficient de l'unité de la commande (ou / `DNQTEC` si l'unité est « 999999999 ») |
| 5 | idem avec `DNPXCE` |
| autre, ou 4 / 5 sans commande ou sans unité de commande | 0 |

Tronqué à 4 décimales (`bcdiv`) ; au-delà de 99 999 : 0. Écarts volontaires au PHP : coefficient « 999999999 » de l'article
compté 1 (règle des sorties de fabrication), quantité commandée nulle → 0 au lieu d'une division par zéro, 1re ligne de
commande de l'article **et de l'indice** (le PHP prenait n'importe quelle ligne de l'article).

## 4. Écarts au PHP (anomalies non reproduites, décision du 07/12)

- Transaction unique et verrou de l'OF (le PHP n'en a pas : une erreur au milieu laissait DOS010 sans A700F, etc.).
- Requêtes paramétrées, société de la session partout.
- Droit contrôlé par le serveur à chaque appel (le PHP le laissait au terminal).
- Unités relues et verrouillées dans la transaction ; mise à jour conditionnée au statut 0 (deux tablettes ne déclarent pas la
  même unité).
- Dépôt et emplacement : paramètres de la société (`DEPOTPRINCIPAL`, `EMPLMS`) au lieu du `custom.ini` (`depotPrincipal`,
  `emplacementMS`). L'analyse générale (§ 4) indiquait « ceux de l'unité » : c'est bien le dépôt principal et l'emplacement de
  mise en stock que le PHP écrit.

## 5. Fichiers

- Partage : `IAtelier.DeclarerFabricationAsync`, `DeclarationFabrication`, `DeclarationFaite`, `AdressesAtelier.DeclarationFabrication`,
  fonction 1 livrée dans `FonctionsAtelier`.
- Serveur : `Services/ReglesDeclaration.cs`, `Services/AtelierService.cs`, `Donnees/AtelierDb2.Declaration.cs`,
  `Donnees/VerrousApplicatifs.cs` (copie de celui des sorties de fabrication : un module n'en référence pas un autre),
  `AtelierModule` (`POST /api/atelier/declaration`).
- Client : `Ecrans/PageDeclarationFab.razor`, `AtelierHttp.DeclarerFabricationAsync` ; styles `app.css` (tablette, lot T1).
- Tests : nouveau projet `tests/NetPrint.Modules.Atelier.Tests` (`ReglesDeclarationTests`) ; `ReglesAtelier` (adresses T1).

## 6. À vérifier en recette

- Paramètres de la société 8 : `DEPOTPRINCIPAL`, `EMPLMS`, `TYPESTOCKPF` (valeurs par défaut 1, 888, P1 du script
  `20261207-1200_SAASPARDEF_atelier.sql`) — à confirmer avec ceux du `custom.ini` de PPG.
- Longueur de `OPERATEUR_FABRICATION` (le PHP y écrit le login, comme ici).
- Journalisation de PROD_ENTITE et AB0020 (verrous `WITH RS USE AND KEEP EXCLUSIVE LOCKS` sous contrôle de validation).
- Déclaration d'une unité, puis la même sur une 2e tablette : refus « a déjà été fabriquée ».
