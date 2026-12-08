# Application tablette « ProduitsFinisPPG » : analyse (07/12/2026)

*Sans code. Source : projet WinDev Mobile 31 `C:\Mes Projets Mobile\ProduitsFinisPPG` (Android), mis en mode texte le
07/12/2026 (fenêtres `.wdw`, classe `ControleEchangeReseau.wdc`). Non lisibles : les classes `CEntite`, `CColis`, `CContenu`,
`CEmplArticle`, `CLigneOPR`, `COFArticle` et `ProcéduresGlobales.wdg` (restés en binaire ; leur contenu se déduit de l'usage),
les **libellés** des écrans et des boutons du menu (dans les `internal_properties` codées). Côté serveur, tous les points
d'appel utilisés sont déjà décrits dans [WebServicesPHP.md](../logistique/fiches/WebServicesPHP.md) (installation
`rest_netprint`, variante **GRAPPG**). *(supposé)* = déduit, non vérifié.*

Contexte (Julien, 07/12) : quatre applications gèrent les mouvements de stock sur terminal ; on commence par
**ProduitsFinisPPG**, à reproduire dans un projet propre à la tablette de la solution NetPrint_Prototype. La version tablette
des sorties de fabrication (écran du PC servi en WebAssembly) est abandonnée.

## 1. En bref

- Une application **client léger** : aucune règle métier, aucune base locale. Chaque écran appelle le service web PHP
  `rest_netprint` (REST/JSON, `serveur` paramétrable, défaut `http://www.axilog.net:10080/rest_netprint`) ; c'est le PHP qui
  contrôle et écrit (PROD_ENTITE, A700F, A900F, DOS010, AB0020, EXP517…).
- **19 fonctions** dans le menu, toutes autour des **unités SSCC** (palettes) des produits finis : déclaration de fabrication,
  rangement, transferts, regroupement et groupage de palettes, pré-BL, picking, chargement, déstockage, consultation,
  sortie / destruction, entrée simple, inventaire.
- Modèle d'écran constant : **écran 1** = saisie (scan d'un ou plusieurs SSCC, ou n° de document) + contrôle serveur
  (`PPGcontroleSSCC` avec un **type de contrôle**) ; **écran 2** = récapitulatif des unités renvoyées + bouton Valider qui
  appelle le point d'appel d'écriture ; retour à l'écran 1 vidé pour l'unité suivante.
- Saisie au **lecteur code-barre** (douchette en émulation clavier : touche Entrée interceptée, `WM_KEYDOWN`) ; un SSCC de
  **9 caractères** ajoute automatiquement une ligne vide pour le scan suivant ; clavier virtuel masqué.
- Deux mises en page : **tablette** (écran > 7,1 pouces) et **téléphone** (`FenChangeAgencement(1 / 2)`).
- Session applicative PHP (`USERS_TAB` / `SESSIONS`, expire après 8 h), **droits par fonction** (`AUTO_*`).

## 2. Démarrage, paramétrage, connexion, menu

**Paramètres locaux** (`SauveParamètre`, propres au terminal) :

| Paramètre | Rôle | Obligatoire |
|---|---|---|
| `serveur` | URL du service PHP | oui (testé par `GET /testConnexion/`) |
| `DepotRecepStkNonPaye` | dépôt de réception, stock non payé | oui (≠ 0) |
| `DepotRecepStkPaye` | dépôt de réception, stock payé | oui (≠ 0) |
| `DepotSurplus`, `DepotDéprécié` | dépôts surplus et déprécié (passés au pré-BL) | non |
| `operateur` | dernier opérateur connecté (pré-rempli) | — |

- **FEN_Connexion** : au lancement, sans `serveur` ou si `/testConnexion/` ne répond pas → **FEN_Param**. Saisie opérateur +
  mot de passe → `POST /PPGlogin` `{user, mdp, depot = DepotRecepStkNonPaye}` → réponse désérialisée dans `cUser`
  (session, nom, dépôt et nom du dépôt, droits `auto_*`) → **FEN_Menu**.
- **FEN_Param** (bouton du menu si `auto_param = O`, ou au démarrage) : contrôle des deux dépôts, test du serveur, sauvegarde,
  retour à la connexion.
- **FEN_Menu** : bandeau « opérateur – dépôt », logo chargé du serveur (`/logo2.png`), 19 boutons masqués selon les droits ;
  « Quitter » : confirmation puis `GET /logout/{session}`.
- Erreurs communes (classe `ControleEchangeReseau`) : pas de réseau → « Aucune connexion Internet n'est active, vérifiez
  votre wifi. » ; réponse non JSON → « Une erreur est survenue à la récupération du webservice X. » ; réponse JSON
  `erreurs[].erreur` ≠ "1" → message du serveur affiché tel quel. Certificat HTTPS invalide : **ignoré** (nouvel envoi).

## 3. Les 19 fonctions du menu

N° = rang du bouton dans le menu. **Libellé** = celui du menu (captures de l'éditeur WinDev, 07/12). Le rattachement
libellé → fenêtre suit l'ordre des boutons ; seul le couple 5 / 6 reste à confirmer (« Stockage » ouvre StockageKimmel, de
type RAK « rangement Kimmel », et « Rangement Kimmel » ouvre TransfertCompletEmplacement).
Type = `typeControle` envoyé à `POST /PPGcontroleSSCC/{session}` à l'écran 1.

| N° | Libellé du menu (fonction) | Droit | Écrans | Type | Écriture (point d'appel PHP) |
|---|---|---|---|---|---|
| 1 | **Déclaration de fabrication** | `auto_declaration_fab` | DeclarationFab1 → 2 | MES | `POST /GRAGenereSortieFab` |
| 2 | **Envoi** (vers Kimmel, emplacement de transit) | `auto_envoi_log` | EnvoiKimmel1 → 2 | ENK | `POST /GRAGenereTransit` |
| 3 | **Réception déstockage** | `auto_reception_destockage` | ReceptionDestockage1 → 2 → 3 | — (contrôle en commentaire) | `POST /GRARegroupementPalette` |
| 4 | **Réception** (retour de Kimmel) | `auto_reception_log` | ReceptionKimmel1 → 2 | REK | `POST /GRAGenereReceptionKimmel` |
| 5 | **Stockage** *(à confirmer, voir ci-dessus)* | `auto_rangement_log` | StockageKimmel1 → 2 → 3 | RAK | `POST /GRAStockageKimmel` |
| 6 | **Rangement Kimmel** *(à confirmer)* — transfert complet d'un emplacement | `auto_rangement_log` | TransfertCompletEmplacement1 → 2 | — | `POST /genereTransfertEmplacement` |
| 7 | **Fusion palettes** | `auto_groupe_ref` | RegroupementPalettes1 → 2 | REG | `POST /GRARegroupementPalette` |
| 8 | **Reconditionnement/Groupage** (palette « G ») | `auto_groupe_ref` | GroupagePalette1 → 2 → 3 → 4/5, 6/7 (picking), 8/9 (reconditionnement) | APG, APGP, REP | `GRACreerPaletteGroupee`, `GRAAjoutePalette`, `GRAAjoutePalettePicking`, `GRAReconditionnePalette`, `GRARetirePalette` |
| 9 | **Prépa** (pré-BL : pointage des palettes) | `auto_sortie_prepa` | PreBL1 → 2 → 3 | — | `preBLPointePalette`, `preBLDepointePalette`, `editeFicheExpedition` |
| 10 | **Picking prépa** | `auto_sortie_prepa` | PrepaPicking1 → 2 → 3 | PREPI | `PPGpreBLPalettePicking` |
| 11 | **Chargement expédition** | `auto_expedition` | ChargementExpedition1 → 1B → 2 → 3 | EXP | `POST /preBLExpediePalette` |
| 12 | **Déstockage** ⚠ | `auto_destock` | Destockage1 → 2 → 3 | — | `destockagePointePalette`, `destockageDepointePalette`, `supprimeCarton` |
| 13 | **Informations unité** ⚠ | `auto_consultation` | InformationsUnite1 → 2 / 3 | — | `GRAediteEtiquetteSSCC` (réédition d'étiquette) |
| 14 | **Consultation d'une référence** | `auto_consultation` | EmplacementReference1 → 2 → 3 | — | lecture seule (`getEmplacementsArticle`, `GRAGetEntite`) |
| 15 | **Consultation d'un emplacement** | `auto_consultation` | ConsultationEmplacement1 → 2 | — | lecture seule (`getUnitesEmplacements`) |
| 16 | **Sortie - Destruction** ⚠ (détail ou global) | `auto_destruction` | SortieDestructionUnite1 → Detail1 ou Global1 → 2 → 3 → SortieDestructionUnite2 | SOR | `GET /APGenereSortie` |
| 17 | **Transfert de dépôt** (détail ou global) | `auto_transfert_surplus` | TransfertDepot1 → Detail1 → 2, ou Global1 → 2 → 3 | TRD | `POST /APGenereTransfertDepotDetail`, `GET /APGenereTransfertDepotGlobal` |
| 18 | **Entrée simple** (entrée en stock sans SSCC existant) | `auto_destruction` *(sic)* | EntreeSimple1 → 2 | — | `GET /APGenereEntreeSimple` |
| 19 | **Inventaire** ⚠ | `auto_inventaire` | InventaireSSCC1 | — | `POST /pointeSSCC` |

⚠ Dans l'éditeur, les boutons Déstockage, Informations unité, Sortie - Destruction et Inventaire sont hachurés en gris
(invisibles à l'ouverture) et le code du menu ne les rend jamais visibles : ils ne seraient donc **jamais affichés**,
quels que soient les droits *(à confirmer sur un terminal)*. La fiche d'une unité (InformationsUnite2) reste ouverte depuis
presque toutes les autres fonctions (appui sur une unité de la liste).

Lectures communes : `GRAGetEntite` (fiche d'une unité, avec son groupage), `emplacement/{code}` (contrôle d'un emplacement),
`APDepots` / `depot/{code}` (dépôts), `getofarticles` (articles d'un OF), `PPGpreBL` (pré-BL avec les quatre dépôts du
paramétrage), `destockage`, `articleJPEG.php` (photo de l'article, FEN_Image).

**Fenêtres présentes mais jamais ouvertes** (aucun appel, ni du menu ni d'un autre écran) : ConditionnementUnites1 à 5,
ContenuConditionnement1 et 2, MiseEnStockMagasin1 et 2, MiseEnStockSurplus1 et 2, TransfertSurplusMagasin1 et 2,
SortieStockPrepa1 à 4. Héritées du projet `StocksArticles` *(supposé)* ; **non reprises** sauf décision contraire.

## 4. Fonction 1 : déclaration de fabrication (détail)

C'est elle qui remplace le refus « Cet OF a des articles gérés par unités (SSCC) » des sorties de fabrication.

1. **DeclarationFab1** : une zone « Unité » (scan du SSCC). Vide → « L'unité doit être saisie. ». `POST /PPGcontroleSSCC`
   `{sscc: [unité], typeControle: "MES"}` : le PHP vérifie que l'unité existe et est **déclarée (statut 0)** — SSCC
   pré-imprimé, pas encore fabriqué ; refus affiché tel quel.
2. **DeclarationFab2** (reçoit la réponse du contrôle) : affiche l'unité, l'article, la désignation, la référence imprimée,
   le client, l'OF (n°/clé), l'emplacement, la quantité de l'unité ; interrupteur **« À solder »**.
3. **Valider** → `POST /GRAGenereSortieFab/{session}` `{sscc[], dossier = n° OF + clé, article, indice, quantite, asolder O/N}`.
   Côté PHP (WebServicesPHP.md § 4.3) : DOS010, entrée en stock A700F `MS`, AB0020 (LAQTEF, LASOLD), SYN100 si sous-traité,
   **PROD_ENTITE statut 1** (date, opérateur, dépôt, emplacement, ligne de fabrication), SPF010 (dernière fabrication),
   STOREVNAV. Une unité par validation.
4. Retour à l'écran 1, zone vidée, prêt pour le scan suivant.

Points notés : une seule unité par déclaration (le tableau `sscc` n'en contient qu'une) ; pas de choix de dépôt ni
d'emplacement (le PHP écrit le dépôt principal et l'emplacement de mise en stock du `custom.ini`) ; la quantité est celle de
l'unité (pas de saisie). **Livré au lot T1** : [analyse-T1.md](analyse-T1.md).

## 5. Ergonomie à reproduire

- Écrans très simples, gros caractères, **portrait**, une action par écran, bouton Valider / Suivant en bas.
- Focus permanent sur la zone de scan ; Entrée de la douchette = validation ; liste de scans multiples (zone répétée « Unité 1,
  Unité 2… », contrôle de doublon « L'unité doit être unique. ») pour les fonctions par lot (REG, REK, EXP, TRD, SOR…).
- Message bloquant plein écran (FEN_Message) pour les erreurs de scan ; « Lots attribués : … » après regroupement, groupage,
  entrée simple, transfert global.
- Palette groupée (SSCC commençant par **G**) affichée en jaune, sans quantité ni OF.
- Réédition d'étiquette SSCC et fiche d'expédition : envoyées à l'impression par le serveur (profil = opérateur).

## 6. Décisions (Julien, 07/12)

1. **Découpage en lots** (§ 7), au choix de Claude.
2. **Règles reprises en C#** dans le prototype (plus d'appel au PHP), avec une transaction par validation, comme les sorties
   de fabrication ; les anomalies du PHP (WebServicesPHP.md § 10) ne sont pas reproduites.
3. **Comptes et droits : `USERS_TAB`** (login, mot de passe MD5, droits `AUTO_*`), comme aujourd'hui. Les terminaux gardent
   leurs comptes ; la connexion de la tablette ne passe donc plus par le profil IBM i (décision du 03/12 remplacée pour la
   tablette).
4. **Paramètres par société** : dépôts de réception payé / non payé, surplus, déprécié (aujourd'hui par terminal).
5. **Réutiliser ce qui existe** sans le recoder : connexion et session « poste atelier », isolation par le serveur
   (`PosteAtelier`, `RestrictionAtelier`), hébergement WebAssembly, connexion en portrait (07/12), écrans et contrôles déjà
   écrits pour les sorties de fabrication (règles DOS010 / A700F / AB0020 / STOREVNAV / SYN100), modification SSCC (SF5 :
   parcours des transferts A900F).
6. La version tablette des sorties de fabrication (client WebAssembly de l'écran du PC, son API) est **retirée** ; l'écran
   du PC reste tel quel.

## 7. Lots

_État au 08/12/2026 : T0 à T6 faits le 07/12 et fusionnés dans `main` (#205 à #207). Détail et écarts au WinDev / PHP dans chaque analyse : [T0](analyse-T0.md), [T1](analyse-T1.md), [T2](analyse-T2.md), [T3](analyse-T3.md), [T4](analyse-T4.md), [T5](analyse-T5.md), [T6](analyse-T6.md)._

| Lot | État | Contenu | Pourquoi dans cet ordre |
|---|---|---|---|
| **T0** Socle | ✅ 07/12 | Nouveau projet tablette (client WebAssembly + module serveur) ; retrait de la tablette des sorties de fabrication ; connexion par `USERS_TAB` (session, droits `AUTO_*`), paramétrage, menu des 19 fonctions filtré par les droits ; paramètres par société ; lecture et contrôle d'un SSCC (`PPGcontroleSSCC` : socle commun à tous les types) ; fiche d'une unité (`GRAGetEntite`, InformationsUnite2) | Tout le reste s'appuie dessus |
| **T1** Déclaration de fabrication | ✅ 07/12 | Fonction 1 (MES, `GRAGenereSortieFab`), en réutilisant l'écriture des sorties de fabrication + passage de PROD_ENTITE au statut 1 | Le besoin qui a lancé le projet |
| **T2** Consultations | ✅ 07/12 | Fonctions 14, 15 (et 13 si elle est utilisée) ; réédition de l'étiquette SSCC | Lecture seule, rapide, utile tout de suite |
| **T3** Rangement et transferts | ✅ 07/12 | Fonctions 5, 6, 17, 18 (emplacements, transferts de dépôt détail / global, entrée simple) | Mouvements A700F / A900F de base |
| **T4** Kimmel | ✅ 07/12 (sans la fonction 3) | Fonctions 2, 3, 4 (envoi en transit, réception, réception déstockage) | Dépend des transferts (T3) |
| **T5** Palettes | ✅ 07/12 | Fonctions 7, 8 (fusion, groupage, picking dans un groupage, reconditionnement ; lots attribués) | Compteurs SSCC « P » / « G » |
| **T6** Expédition | ✅ 07/12 | Fonctions 9, 10, 11 (pré-BL, picking, chargement ; fiche d'expédition) | Dépend des palettes (T5) |
| **T7** Si utilisées | ⏳ si utilisées | Fonctions 12, 16, 19 (déstockage, sortie / destruction, inventaire) | Boutons jamais affichés aujourd'hui (§ 3) |

## 8. Points encore ouverts

_Mis à jour le 08/12/2026._

1. Boutons 12, 13, 16 et 19 : vraiment jamais affichés ? La fonction 13 est livrée comme fiche d'unité ; 12, 16 et 19 restent masqués (T7 abandonné si la réponse est oui).
2. Libellés 5 et 6 (Stockage / Rangement Kimmel) : écrans livrés d'après le PHP, à confirmer sur un terminal.
3. Fenêtres orphelines (§ 3) : confirmer qu'elles ne servent plus.
4. Fonction 3 « Réception déstockage » : non reprise (copie inachevée de l'écran de fusion dans le WinDev, [T4](analyse-T4.md) § 3). Décision de Julien attendue.
5. Recette sur une vraie tablette (portrait) : retours à prendre. Le parcours Playwright en lecture seule est dans `tests/NetPrint.Parcours/Atelier` ; un parcours qui écrit (déclaration, transferts) reste à écrire si besoin.
6. Déploiement sur une autre bibliothèque : scripts `db/db2/20261207-1200` à `-1800` (paramètres `ATELIER`), valeurs SAASPARVAL de la société, tables écrites journalisées (faits sur NP11F, société 8).
