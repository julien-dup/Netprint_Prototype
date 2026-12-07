# Tablette « Produits finis » : lot T0, le socle (analyse, 07/12/2026)

*Suite de [l'analyse de ProduitsFinisPPG](analyse-produits-finis-ppg.md) (§ 6 décisions, § 7 lots). Sans code.*

## 1. Ce que T0 livre

Une tablette qui se connecte avec un compte `USERS_TAB`, affiche le menu « Produits finis » filtré par les droits, scanne un
SSCC et ouvre sa fiche. Aucune écriture de stock (elles arrivent avec T1). La saisie des sorties de fabrication sur tablette
est retirée.

## 2. Projets

Même découpage que le lot SF0 (03/12, [guide technique](../guide-technique/fondations/atelier.md)), renommé pour la tablette :

```
src/Modules/
  NetPrint.Modules.Atelier.Partage   adresses, IAtelier (contrat), objets échangés ; seule dépendance : composants Blazor
  NetPrint.Modules.Atelier.Client    WebAssembly : RoutesAtelier, LayoutAtelier, menu, écrans, AtelierHttp
  NetPrint.Modules.Atelier           serveur : DescriptionModule, services (règles), DB2, API /api/atelier/…
```

- **Repris tels quels** (déplacés, pas réécrits) : `RoutesAtelier`, `LayoutAtelier` (bandeau opérateur, « Changer
  d'opérateur »), `Program.cs` du client, la page de connexion en portrait (`ConnexionAtelier`, 07/12), `PosteAtelier`
  (Socle), `RestrictionAtelier`, le rendu WebAssembly sous `/atelier` (`App.razor`, `Program.cs`), le test d'architecture
  `ReglesAtelier` (adapté au nouveau projet).
- **Retirés** des sorties de fabrication : `NetPrint.Modules.SortiesFabrication.Client`, l'API `/api/fabrication/sorties`,
  le lien « Tablettes de l'atelier » de l'écran PC. Le projet `…SortiesFabrication.Partage` est fondu dans le module (il n'a
  plus qu'un seul consommateur, le PC). L'écran PC ne change pas.

## 3. Connexion par `USERS_TAB`

Comme `POST /PPGlogin` (WebServicesPHP.md § 2.2, § 5.1), mais dans le serveur NetPrint :

1. Page `/atelier/connexion` (déjà en portrait) : **utilisateur**, mot de passe, société (pré-remplie par le lien
   `/atelier?societe=8`, puis retenue sur la tablette).
2. Contrôle : `USERS_TAB.LOGIN` = utilisateur et `MDP` = MD5 hexadécimal du mot de passe, dans la bibliothèque de la société ;
   jointure B100F pour le dépôt et son libellé. Requête **paramétrée** (le PHP concatène).
3. Session NetPrint (cookie) avec le claim `poste = atelier`, comme le 03/12 ; le **profil** de la session est le login
   `USERS_TAB` (écrit dans `OPERATEUR_*` de PROD_ENTITE et `MVPRO` des mouvements, comme le PHP). On n'écrit pas `SESSIONS`
   (propre au PHP) ; `USERS_TAB.LASTCONNECTION` mis à jour comme le PHP *(à confirmer)*.
4. Les droits `AUTO_*` sont lus à la connexion et **contrôlés par le serveur** à chaque appel (le PHP ne les contrôle pas :
   seul le terminal masquait les boutons).
5. Pas de déconnexion automatique (décision du 03/12) ; « Quitter » = « Changer d'opérateur ».

## 4. Menu et droits

19 fonctions (analyse § 3), dans l'ordre et avec les libellés du menu WinDev, chacune liée à son droit. Une fonction non
encore livrée est affichée grisée « bientôt ». Les quatre boutons jamais visibles (12, 13, 16, 19) ne sont pas affichés tant
que leur usage n'est pas confirmé.

| Droit (`cUser`, JSON du PHP) | Fonctions |
|---|---|
| `auto_declaration_fab` | 1 |
| `auto_envoi_log` | 2 |
| `auto_reception_destockage` | 3 |
| `auto_reception_log` | 4 |
| `auto_rangement_log` | 5, 6 |
| `auto_groupe_ref` | 7, 8 |
| `auto_sortie_prepa` | 9, 10 |
| `auto_expedition` | 11 |
| `auto_destock` | 12 |
| `auto_consultation` | 13, 14, 15 |
| `auto_destruction` | 16, 18 |
| `auto_transfert_surplus` | 17 |
| `auto_inventaire` | 19 |
| `auto_param` | paramétrage (remplacé par les paramètres société, § 5) |

## 5. Paramètres par société

Dans les paramètres de Julien (`SAASPARDEF` / `SAASPARVAL`, niveau société, domaine **`ATELIER`**), comme les marges des
offres. Ils remplacent les paramètres du terminal **et** le `custom.ini` de l'installation PHP :

| Clé | Origine | Valeur PPG / Graphidecor (custom.ini) |
|---|---|---|
| DEPOTRECEPNP / DEPOTRECEPP | terminal : dépôts de réception stock non payé / payé | à relever sur un terminal |
| DEPOTPRINCIPAL / DEPOTSURPLUS / DEPOTPRINCIPALP | custom.ini | 1 / 2 / 3 |
| DEPOTKIMMEL / DEPOTKIMMELP | custom.ini | 21 / 23 |
| DEPOTSDEPRECIES | custom.ini + terminal (« dépôt déprécié ») | 4 |
| EMPLMS / EMPLPREPA / EMPLPREBL / EMPLTRANSIT / EMPLDESTOCK | custom.ini | 888 / PREPA / DESTOCK / TRANSIT / DESTOCK |
| TYPESTOCKPF | custom.ini | P1 |
| PARTIEFIXESSCC | custom.ini : préfixe GS1 d'un SSCC saisi sur 9 chiffres | vide (Graphidecor) |
| (codes de mouvement A700F / A900F : TD, EC, SS, ES, DU, TP, TS, TK) | custom.ini | ajoutés avec les lots qui les écrivent |

Script `db/db2/20261207-1200_SAASPARDEF_atelier.sql` (définitions) ; les valeurs se saisissent par société.

## 6. Contrôle d'un SSCC et fiche d'une unité

- **Lecture d'un SSCC** : complété par `PARTIEFIXESSCC` s'il fait 9 caractères ; PROD_ENTITE de la société (le PHP oublie
  parfois la société : WebServicesPHP.md § 10).
- **Contrôle** (`PPGcontroleSSCC`) : existence, puis règles du type (MES, ENK, REK, RAK, REG, APG, APGP, REP, TRD, PREPI,
  EXP, SOR). T0 livre le cadre et les contrôles communs ; chaque lot ajoute ses types.
- **Fiche d'une unité** (`GRAGetEntite` → InformationsUnite2) : SSCC, article et désignation, référence imprimée, client, OF,
  quantité, dépôt, emplacement, statut, dates et opérateurs (fabrication, mise en stock, colisage, préparation), OPR,
  commande, BL, SSCC d'origine / de retour, palette groupée. Bouton « Réimprimer l'étiquette » : T2.

## 7. Ce que le code PHP a précisé (07/12, `articles_controllerGRAPPG.php`)

- **PPGlogin** : `USERS_TAB` (`LOGIN` comparé à l'identique, `MDP = MD5HASH_HEX(mot de passe sans blancs)`, fonction SQL de
  l'IBM i), colonnes lues : `NOM` et les droits `AUTO_PARAM`, `AUTO_DECLARATION_FAB`, `AUTO_ENVOILOG`, `AUTO_RECEPDESTOCK`,
  `AUTO_RECEPLOG`, `AUTO_RANGELOG`, `AUTO_GROUPEREF`, `AUTO_SORTIE_PREPA`, `AUTO_EXPE`, `AUTO_DESTOCK`, `AUTO_CONSULTATION`,
  `AUTO_DESTRUCTION`, `AUTO_TRANSFERT_SURPLUS`, `AUTO_INVENTAIRE` (et d'autres que ProduitsFinisPPG n'utilise pas). Le dépôt
  du terminal (`DepotRecepStkNonPaye`) doit exister dans B100F (produit cartésien `users_tab, b100f`) : son libellé `DDIR`
  est le « nom du dépôt » du bandeau. Puis `SESSIONS` (+ 8 h) et `USERS_TAB.LASTCONNECTION = CURRENT_DATE`. `USERS_TAB` n'a
  pas de colonne société : un compte vaut pour toutes les sociétés de la bibliothèque.
- **PPGcontroleSSCC** : existence de chaque SSCC (seule requête préparée), puis par unité : « épuisée » si ce n'est pas une
  palette « G » et que sa quantité est 0, puis les règles du type (MES : statut 0, sinon « a déjà été fabriquée » ; les autres
  types : lots suivants). Le premier refus arrête tout.
- **GRAGetEntite** : SSCC de moins de 9 caractères complété de zéros (le préfixe `partieFixeSSCC` est **commenté** dans
  la variante GRA) ; palette « G » : la palette et ses unités (`PALETTE_GROUP`), date de création ; sinon l'unité, hors
  statut 6.

## 8. Livré (lot T0, 07/12, à compiler)

| Projet / fichier | Contenu |
|---|---|
| `NetPrint.Modules.Atelier.Partage` | `AdressesAtelier`, `IAtelier` (session, fiche d'une unité, contrôle d'unités), `FonctionsAtelier` (19 fonctions, droits, livrées / masquées), `RefusApi` |
| `NetPrint.Modules.Atelier.Client` | `RoutesAtelier`, `LayoutAtelier` (bandeau nom – dépôt, « Changer d'opérateur »), `PageMenu` (`/atelier/produits-finis`), `PageInformationsUnite` (fonction 13 : scan, fiche, palette groupée), `AtelierHttp` |
| `NetPrint.Modules.Atelier` | `AtelierModule` (API `/api/atelier` : `session`, `unite`, `controle` ; sessions d'atelier seulement), `AtelierDb2` (USERS_TAB, B100F, SAASPAR*, PROD_ENTITE), `AtelierService` (droits relus et contrôlés à chaque appel), `ComptesAtelier` (connexion), `ControlesUnites` (cadre de PPGcontroleSSCC, type MES), `ParametresAtelier` |
| `NetPrint.Web` | connexion de l'atelier par `USERS_TAB` (`EndpointsAtelier`, page « Utilisateur »), redirection `/atelier` → menu, isolation sur `AdressesAtelier`, rendu WebAssembly du nouveau client, styles du menu et de la fiche |
| Sorties de fabrication | client tablette et API supprimés ; lien « Tablettes de l'atelier » retiré de l'écran PC |
| `db/db2/20261207-1200_SAASPARDEF_atelier.sql` | définitions du domaine ATELIER (dépôts, emplacements, type de stock, préfixe SSCC) ; valeurs à saisir par société |
| Tests | `ReglesAtelier` (adresses de la tablette, dépendances du client), `ReglesArchitecture` (module Atelier) |

**Écarts voulus avec le PHP** : requêtes paramétrées ; société de la session partout ; droits contrôlés par le serveur ; pas
de table `SESSIONS` (cookie NetPrint) ; « épuisée » écrit avec l'accent.

**À vérifier à l'essai** : la fonction `MD5HASH_HEX` est cherchée au catalogue (`QSYS2.SYSROUTINES`, bibliothèque des
données en priorité) ; le format des colonnes `DATE_ENT_STOCK` / `DATE_SOR_STOCK` (affichées telles quelles si ce ne sont
pas des dates).

## 9. Reste à fournir

- Les valeurs des paramètres d'un terminal PPG (dépôts de réception payé / non payé, surplus, déprécié) pour les saisir dans
  SAASPARVAL.
