# Sorties de fabrication : nouveau module (analyse, 03/12/2026)

*Sans code. Sources : RPG `DOS600` / `DOS600FM` (NP11, § 9) et projet WinDev `C:\Mes Projets\SortiesFabrication` (WinDev 31, exécutable 1.118 ; FEN_SortiesFabrication
modifiée le 11/11/2026, FEN_ModificationSSCC le 16/11/2026). Composants externes compilés, non lus : Connexion,
RechercheArticle, RechercheDepot, RechercheDossiers, RechercheEmplacement. Paramètres de l'exécutable : société 8, NP11F / NP11P.*

## 1. Ce que fait SortiesFabrication.exe

La **déclaration de ce qui sort de fabrication** d'un OF de mise en stock (AB001 type 2) : pour chaque article à fabriquer
(AB0020), la quantité produite, sa date et l'endroit où elle entre en stock. Une sortie de fabrication est une ligne **DOS010** et,
pour un article géré en stock, une **entrée en stock** A700F (code mouvement `MS`, lot = n° d'OF 5 c. + clé).

| Action (liste « Action ») | Ce qu'elle fait |
|---|---|
| **1. Saisie** | Liste des articles à fabriquer de l'OF (tous, ceux choisis dans FEN_ArticlesAB0020, ou un article) ; par article, jusqu'à **5 répartitions** (quantité, dépôt, emplacement, observation), date, emballage par, poids unitaire, case « Solder », case « Ignorer » |
| **2. Modification** | Sorties déjà faites (DOS010) de chaque article : date, quantité, dépôt, emplacement, emballage par, poids, observation ; quantité à 0 = suppression. Les sorties hors de la période de stock ouverte sont en lecture seule |
| **3. Modification SSCC** | OF déclarés sur la **tablette** (PROD_ENTITE) : annulation d'unités (SSCC) fabriquées ou en stock, ou changement de quantité d'une unité à quantité variable (AGESTU = 2), en défaisant ses transferts de dépôt |

Aides de saisie de la saisie (FI_Creation) : valeurs par défaut appliquées aux lignes vides (date, dépôt, emplacement,
quantité, emballage par, poids, observation), « Tout remplir » (reste à fabriquer dans la 1re quantité), remises à blanc par
colonne, « Ignorer tous », « Solder tous ». « Valider » ou « Valider et recharger » (reste sur l'OF).

## 2. Paramètres lus (à reprendre dans `IParametresSaas` ou en lecture des tables, jamais en dur)

| Table | Zones | Rôle |
|---|---|---|
| AA0007 | SOP20 | Mode de valorisation des entrées (voir § 4.4) |
| STO005 | PSTSNE, PSTSP1 / 2 / 3, PSTSSF, PSDEPP | Type de stock selon l'article (ATYPEA 1 = négoce, 2 = produit fini selon ATYFAC 1 / 2 / 3, 3 = semi-fini) ; dépôt principal |
| DOS005 | POPT04 | Valoriser les entrées MS |
| DOS005 | PDDEVT (7e car. « D ») | « Solder » coché par défaut |
| DOS005 | PDDEVT (4e car. « O ») | Recopier l'emballage par saisi dans l'article s'il est vide |
| DOS005 | POPT01, PTOLCQ | Contrôle de la quantité saisie contre la quantité réellement fabriquée (PAT105F), tolérance en % |
| DOS005 | POPT07 | Ventilation automatique du surplus (FEN_SaisieSurplus) |
| AH00F | CEMPD du code `MS` | Emplacement proposé |
| AG00F | TSEMP, TSAA, TSMM | Type de stock géré par emplacement ; période de stock ouverte |
| EVE005 | EVAOP1 | Événement 9011 (OF soldé en quantité insuffisante) |
| DOS008 | PSAUTO, PSTYPS, PSCMVT, PSCOEF, PSPRA (+ période AG00F de PSTYPS) | Sortie automatique des caisses d'emballage sur réservation (§ 4.6) |
| AB001 | CCOP11 | Message de synchronisation SYN100 « SF » à la validation |

## 3. Contrôles au chargement de l'OF

- N° et clé obligatoires ; OF existant ; **type 2** (« dossier de mise en stock ») ; **non soldé** (CCTAGS ≠ D) ; **non
  sous-traité** (CCOP10 ≠ O).
- Saisie et modification : refus si **un** article de l'OF est géré par unités (SPF010.AGESTU renseigné) : « Veuillez utiliser
  l'application tablette ». Modification SSCC : refus si l'OF n'a aucune unité dans PROD_ENTITE.
- Article donné : il doit exister et être dans les articles à fabriquer (voir anomalie A3).
- **Lot bloqué** (CQU150, qualité) pour l'OF entier ou pour un article : le dépôt doit alors être de type quarantaine
  (B100F.DSTYPE = Q).
- **Verrou PRTLCK « DOSSIER »** (société 4 + OF 5 + clé), posé au chargement, levé à la validation, à l'annulation et à la
  fermeture ; « Le dossier est en cours de modification par … ».

## 4. Règles de la saisie

### 4.1 Lignes proposées
Articles à fabriquer AB0020 de l'OF (hors lignes LATYPE = S), non soldés sauf « Avec soldés », triés par article, indice,
commande. Par ligne : référence d'impression, désignation, quantité à fabriquer (LAQTEC), déjà fabriquée (LAQTEF), reste,
commande servie (LADOSC / LACLDC) et quantité affectée à la commande (LAQTEA). Signalés : **surplus** (déjà fabriqué > affecté,
ligne liée à une commande), **soldée**, fabriqué > à fabriquer.
Valeurs proposées : dépôt de la ligne (LADEPD), sinon dépôt principal ; emplacement par défaut du code MS ; poids unitaire et
emballage par de l'article (voir anomalie A4) ; date du jour ; DLU = LADLU de la ligne, sinon date + ANBDLU mois. Dépôt et
emplacement grisés pour un article non stocké ; emplacement grisé si le type de stock n'est pas géré par emplacement.

### 4.2 Contrôles à la validation (lignes non ignorées)
- Date valide et **dans la période de stock ouverte** du type de stock de l'article (AG00F).
- Pas d'**inventaire en cours** sur l'article (STOIND).
- Pour chaque répartition : dépôt obligatoire et existant (quarantaine si lot bloqué), emplacement obligatoire et existant
  (STO050) si géré, quantité obligatoire si un dépôt ou un emplacement est saisi ; au moins une quantité par ligne.
- POPT01 : total saisi comparé à la production déclarée (somme PAT105F.SFQTE de l'OF et de l'article) : refus au-dessus,
  refus en dessous de la tolérance. **Le refus ne joue qu'une fois** par ligne : un second clic sur Valider passe (c'est un
  avertissement).
- POPT07, **surplus** : si ce qui entre au dépôt principal, ajouté aux sorties déjà faites pour la même commande, dépasse la
  quantité affectée à la commande, FEN_SaisieSurplus propose la répartition entre le dépôt principal (jusqu'à l'affecté) et un
  dépôt de type **surplus** (DSTYPE = S), emplacement par emplacement, 5 lignes au plus. Valider la fenêtre réécrit les
  répartitions de la ligne et **n'enregistre pas** : il faut valider à nouveau. Plus de deux dépôts : message, pas de
  ventilation.

### 4.3 Écritures (par répartition saisie)
1. **DOS010** : n° de sortie = max + 1 de l'OF, date, quantité, état `D` (soldé : case cochée ou total ≥ à fabriquer) sinon `P`,
   observation, article, emballage par, poids, commande, dépôt, emplacement, SFEDIT = N.
2. Article stocké (ASTK = O) : **A700F** entrée `MS` / `E`, type de stock de l'article, lot = OF + clé, dossier = la
   **commande** servie, observation (25 c.), quantité, unité `UN`, prix (§ 4.4), profil, ligne = n° de sortie DOS010,
   emplacement, date et n° chrono (procédure `AttributionNChrono` du composant, non lue).
3. Article stocké, poids, emballage ou DLU connus : **AL00F** du lot (type, dépôt, article, lot) mis à jour (PLPSD1, PLEMB1,
   PLDLU) ou créé (période AAMM, famille, sous-famille).

Par article ensuite : **AB0020** LAQTEF += total, LASOLD = O si soldé ; recalcul du stock **STOREVNAV** par dépôt touché ;
**événement 9011** (EVE100NAV) si l'article est soldé avec moins que l'affecté (ou que l'à fabriquer quand rien n'est affecté) ;
**SPF010** : date et OF de la dernière fabrication (ADTFAB, ADRDOS, ADRCLE), emballage par (PDDEVT 4e car.) ; message
**TRTMSGNAV** « DOS600 … SOFA ».
Pour l'OF, après toutes les lignes : **SYN100** (si CCOP11 = O), **AB001.CCQTEF** = somme des sorties DOS010 des articles
stockés, verrou levé.

### 4.4 Valorisation de l'entrée MS (POPT04 = O, selon AA0007.SOP20)
| SOP20 | Prix unitaire |
|---|---|
| blanc, 1 | 0 |
| 2 | Prix de revient du devis de l'OF (D5000F.DEPR) × coefficient de l'unité de l'article (AA00083 « UV ») ÷ quantité du devis (DEQTED) |
| 3 | Prix de revient de l'article (APRVT) |
| 4 | Prix de vente de la 1re ligne de la commande servie (NEG100.DNPUS), converti de l'unité de vente de la commande à celle de l'article ; sans commande : prix de vente de l'article (APVENT) |
| 5 | Comme 4 avec DNPXCE ; sans commande : APRVT |

Un prix > 99 999,9999 est remplacé par 0 sans message. Unité de comptage 999999999 = 1.

### 4.5 Modification
Mêmes contrôles (période, inventaire, quarantaine, dépôt, emplacement). En plus, **pas de stock négatif** quand on baisse une
quantité ou change de dépôt / d'emplacement : stock du lot (AL00F.PLQENT) ou de l'emplacement (AP00F.PEQTE), puis
CTRPOSSTK / CTRPOSEMP à la date d'origine. Écritures : DOS010 et A700F `MS` mis à jour ou supprimés (quantité 0), caisses
recalculées (§ 4.6), AB0020 LAQTEF recalculé et LASOLD, événement 9011, STOREVNAV ; puis CCQTEF et SYN100 comme la saisie.
AL00F (poids, emballage) n'est **pas** mis à jour, pas de message TRTMSGNAV.

### 4.6 Sortie automatique des caisses (DOS008.PSAUTO = O)
À chaque sortie de fabrication, la **caisse d'emballage** de l'article (SPF010.AMATUC, matière 6 c.) sort du stock au dépôt
principal, sur la réservation de l'OF (AJ002 de la ligne d'article, type PSTYPS) : nombre de caisses = arrondi supérieur
(quantité ÷ emballage par × PSCOEF). Contrôles : code caisse et emballage par renseignés, date dans la période de PSTYPS,
stock AK00F suffisant, CTRPOSSTK / POSSTK. Écritures : A700F sortie (code PSCMVT, réservation et ligne), **A20002** si PSPRA
= O, AJ002 (RDQSOR, soldée), AJ001 (soldée quand toutes ses lignes le sont), STOREVNAV de la matière. En cas d'erreur : message,
**la sortie de fabrication est quand même enregistrée**, sans sortie de caisses.

## 5. Modification SSCC (FEN_ModificationSSCC)
Liste les sorties DOS010 de l'OF jointes aux unités PROD_ENTITE (par n° de ligne de fabrication), regroupées par date et
article, avec le statut (0 déclarée, 1 fabriquée, 2 en stock, 3 en prépa, 4 conditionnée, 5 expédiée, 6 sortie ou détruite,
7 retournée). Seules les unités **fabriquées ou en stock** sont modifiables.
- **Annuler une unité** : A700F `MS` et DOS010 diminués (supprimés à 0), AB0020 LAQTEF / LASOLD, PROD_ENTITE remise en
  « déclarée » (ou supprimée si quantité variable), transferts de l'unité supprimés (A900F, A700F d'origine `T`) ; toutes les
  unités d'un article et d'une date annulées : lignes MS et DOS010 supprimées.
- **Quantité variable** (AGESTU = 2) : quantité de l'unité modifiable ; A700F, DOS010, AB0020, PROD_ENTITE, A900F et transferts
  ajustés.
- Contrôle (refonte du 11-16/11/2026) : le **parcours de l'unité** est reconstitué depuis ses transferts (A900F et paires
  A700F S / E) ; refus si d'autres mouvements ont été passés sur l'unité, si un transfert est incomplet, ne s'enchaîne pas ou
  porte une autre quantité, ou si la position finale diffère de PROD_ENTITE ; puis CTRPOSEMP à chaque étape.
- STOREVNAV pour chaque dépôt du parcours.

## 6. Tables

| Lues | Écrites |
|---|---|
| AB001, AB0020, SPF010, AA00083 (UV), NEG100, B100F, AA0003, C000F, D5000F, CQU150, STOIND, STO050, AG00F, PAT105F, AL00F, AP00F, AK00F, AJ002, PROD_ENTITE, A900F, AH00F, paramètres § 2 | DOS010, A700F, AL00F, AB0020, AB001 (CCQTEF), SPF010 (ADTFAB, ADRDOS, ADRCLE, AEMBP), AJ001, AJ002, A20002, PROD_ENTITE, A900F, SYN100, PRTLCK |
| Programmes IBM i appelés : STOREVNAV (recalcul du stock), EVE100NAV (événement 9011), TRTMSGNAV (message DOS600 « SOFA »), fonctions CTRPOSSTK, CTRPOSEMP, POSSTK | |

## 7. Anomalies relevées

| N° | Anomalie | Dans le SaaS |
|---|---|---|
| A1 | Aucune transaction : une erreur SQL affiche un message et la suite continue (DOS010 écrit sans A700F, A700F sans AB0020…) ; SQL concaténé | Une transaction par validation, paramètres |
| A2 | N° de sortie DOS010 et de ligne A20002 = max + 1 lu hors verrou | Calcul dans la transaction, sous le verrou de l'OF |
| A3 | Contrôle « article dans les articles à fabriquer » : apostrophe mal placée dans la requête, qui échoue sans message ; le contrôle ne joue jamais | Contrôle réel |
| A4 | Poids et emballage par du lot (AL00F) lus puis écrasés par ceux de l'article (variables locales jamais remplies) | Lot d'abord, sinon article (à confirmer) |
| A5 | AL00F cherché sans l'indice de l'article, créé avec un indice à blanc | Indice pris en compte |
| A6 | Sortie de caisses : la ligne DOS010 rattachée est prise par n° de répartition (1 à 5) dans la liste des seules répartitions remplies : décalée si une répartition est vide | Rattachement par sortie |
| A7 | Caisses en erreur : la sortie de fabrication passe, les caisses ne sortent pas, seul un message le dit | **Gardé comme le WinDev** (Julien, 03/12) : sortie enregistrée, caisses non sorties, message |
| A8 | Contrôle POPT01 levé par un second clic, sans le dire | Voulu (DOS600 : quantité « forçable ») ; dans le SaaS, confirmation explicite « Forcer » |
| A9 | Modification SSCC : AB001.CCQTEF et SYN100 pas mis à jour | Mêmes suites que la saisie |
| A10 | Prix > 99 999,9999 remplacé par 0 sans message ; unité `UN` en dur | **0 gardé, avertissement AVANT l'enregistrement** (Julien, 03/12) : « Enregistrer quand même » (fait en SF1) ; unité `UN` gardée |
| A11 | Verrou PRTLCK sans expiration (reste si le poste plante) | Comme le reste du prototype (`VerrouPrtlckDossierDb2`) |
| A12 | Un seul article géré par unités bloque tout l'OF (« application tablette ») | **Gardé : tout l'OF est bloqué** (Julien, 03/12) |
| A13 | Procédure `ValidationCreationSvgd` (ancienne version) restée dans le projet | Non reprise |

## 8. Ce que le prototype a déjà

| Besoin | Déjà dans le prototype |
|---|---|
| OF, articles à fabriquer, réservations | Module Production : `ArticlesAFabriquer` (AB0020, DOS591), `ReservationsDossier` (AJ001 / AJ002), `ReservationEmballage`, `OuvertureOf`, liste et fiche des dossiers de fabrication |
| Verrou PRTLCK « DOSSIER » | `VerrouPrtlckDossierDb2` (Production), `VerrousApplicatifs` (Logistique) |
| Mouvements A700F, contrôle de stock, recalcul | Logistique (BL, OPR, pré-BL, retours) : insertion A700F (MVCHRO = heure HHMM), CTRPOSSTK / CTRPOSEMP, appel STOREVNAV ; `ReglesStock` ; Noyau `Stock` (réservé, attendu) |
| PROD_ENTITE, SSCC, statuts | Logistique (pré-BL palettes, EXP540, préparation) |
| Contrôle d'emplacement STO050 | Fiche article (Noyau) |
| Grilles, export Excel | Charte (`LignesGrille`) |

Manquent : saisie des sorties (DOS010), entrée MS et AL00F, valorisation SOP20, ventilation du surplus, sortie automatique des
caisses, annulation d'unités SSCC avec parcours des transferts, recherche de dépôt et d'emplacement en fenêtre.

## 9. DOS600 : la version IBM i (ancien NetPrint)

Programme RPG `DOS600` (« Création et mise à jour des sorties de fabrication », 1993, repris jusqu'en 2011, 4 223 lignes,
écran DOS600FM). Le WinDev en est la réécriture : mêmes tables, mêmes paramètres, mêmes messages. Ce que DOS600 apprend en plus :

| Point | DOS600 | WinDev | Retenu pour le SaaS |
|---|---|---|---|
| Types de dossier | **1** (fabrication client : sortie sans stock) et **2** (mise en stock) ; 3 et 4 refusés | 2 seulement | Types 1 et 2 (à confirmer) |
| Enchaînements après la sortie | Fenêtre « Saisir un BL » (EXP010), « Solder ce dossier » (DOS700), « Saisir une facture » (FAC085) ; BL et facture pour le type 1 | aucun | Liens vers la saisie de BL, le solde et la facture du prototype |
| Stock | Écrit lui-même AK00F, AP00F, AL00F, puis STOCK04 / MAJPMP | A700F + AL00F, puis STOREVNAV | STOREVNAV (comme le reste du prototype) |
| N° chrono MVCHRO | non renseigné | `AttributionNChrono` (composant compilé) | Convention du prototype (heure HHMM) |
| Production déclarée (POPT01) | Refus, quantité « forçable » (2e validation = forcée) | même chose, sans le dire | Bouton « Forcer » explicite |
| Solde de l'article (AB0020.LASOLD) | « D » ou déjà fabriqué **>** à fabriquer | « Solder » ou **≥** | ≥ (WinDev, plus récent) |
| État proposé (D / P) | PDDEVT 7e car. | idem | idem |
| Message de fin | TRTMSG, programme `DOS600` | TRTMSGNAV « DOS600 … SOFA » | idem tant que l'IBM i tourne |
| Unités SSCC, caisses automatiques, fenêtre de surplus | absents (surplus : simple confirmation) | présents | WinDev |

## 10. Module, domaine et tablette

**Décisions de Julien (03/12)** : module à part **« Sorties de fabrication »** dans le domaine **Fabrication** de l'accueil
(`DomainesModule.Fabrication`) ; règles et fonctionnement d'après DOS600 et le WinDev ; la **tablette** de l'atelier ouvre le
module par un **lien direct**, en **WebAssembly**, et **n'a accès à rien d'autre** ; depuis un PC, le module tourne en mode
serveur comme le reste de l'application.

**Faisabilité** : oui. Le prototype est en .NET 10, qui permet le mode WebAssembly et le mode serveur dans la même application.
Conditions :

1. **Deux projets pour le module.** `NetPrint.Modules.SortiesFabrication` (serveur : DB2, règles, API) et
   `NetPrint.Modules.SortiesFabrication.Client` (écrans et contrats, sans DB2). Les écrans parlent à une interface de service :
   sur PC, elle est servie directement par le serveur ; sur tablette, par des appels HTTP à l'API du module (même origine,
   jetons `api/j/…` de la règle 7). Les mêmes écrans servent aux deux.
2. **Règles côté serveur uniquement.** Contrôles et écritures restent dans le service serveur ; le client WebAssembly ne fait
   que la saisie et l'affichage (il est téléchargé dans le navigateur, donc lisible).
3. **Isolation de la tablette, assurée par le serveur.** Une entrée à part (par ex. `/atelier/sorties-fabrication`) avec sa
   mise en page minimale (ni menu, ni accueil, ni bandeau) ; une connexion « poste atelier » dont la session ne porte que le
   droit du module ; une **règle d'autorisation par défaut** qui refuse à cette session tous les écrans et toutes les API sauf
   celles du module. Masquer les menus ne suffit pas : c'est le refus côté serveur qui protège. Le paquet WebAssembly ne contient
   que le module (le code des autres modules n'est jamais envoyé à la tablette).
4. **Rendu.** `App.razor` choisit déjà le mode de rendu par requête : WebAssembly pour l'entrée atelier, serveur sinon.
5. **Réseau.** WebAssembly garde l'écran vivant si le Wi-Fi de l'atelier coupe un instant (le mode serveur perd sa connexion),
   mais l'enregistrement a toujours besoin du serveur. Une vraie saisie hors connexion (file d'attente sur la tablette) serait
   un lot à part.
6. **Coût.** Premier chargement de quelques Mo sur la tablette (mis en cache ensuite) ; un projet de plus ; tests de l'API.

**Décisions de Julien (03/12, suite)** :
- **Un compte par opérateur.** La connexion du prototype vérifie un profil IBM i et son mot de passe, puis le droit à la
  société (PRT000P1 `STEssss`). L'atelier garde ce principe : chaque opérateur se connecte avec son profil, sur une page de
  connexion propre à l'atelier ; le lien direct donné au client porte la société. Le profil doit avoir le droit du module
  (programme `DOS600` dans PRT000P1). **C'est l'entrée par l'atelier qui limite la session**, pas le profil : un opérateur
  qui a aussi un poste de bureau garde ses droits habituels quand il se connecte depuis un PC, et n'a que le module sur la
  tablette. Les mouvements portent le profil de l'opérateur (MVPRO).
- **Types 1 et 2**, comme DOS600.
- **Tablette : saisie seulement.** Modification, modification SSCC et enchaînements (BL, solde, facture) restent sur PC.
- **Pas de saisie hors connexion** pour l'instant.

## 11. Découpage proposé

| Lot | Contenu | Taille |
|---|---|---|
| **SF0** ✅ (03/12, à compiler) | Socle WebAssembly : projet client, rendu par requête, entrée atelier et sa page de connexion (profil de l'opérateur, société du lien), session « atelier », règle d'autorisation par défaut, test d'architecture (aucune autre API accessible depuis une session atelier) | moyen |
| **SF1** ✅ (03/12, à compiler) | Module dans le domaine Fabrication ; contrôles du § 3 (types 1 et 2), verrou ; saisie des sorties (§ 4.1 à 4.4) avec aides de saisie ; une transaction ; STOREVNAV, 9011, TRTMSGNAV, SYN100, CCQTEF ; même écran sur PC et tablette | gros |
| **SF2** ✅ (03/12, à compiler) | Ventilation du surplus (POPT07), production déclarée forçable (POPT01), enchaînements de DOS600 (BL, solde, facture) sur PC | moyen |
| **SF3** ✅ (03/12, à compiler) | Sortie automatique des caisses (DOS008) en création et en modification | moyen |
| **SF4** ✅ (03/12, à compiler) | Modification et suppression des sorties (§ 4.5) | moyen |
| **SF5** ✅ (04/12, à compiler) | Modification SSCC (§ 5) | moyen à gros |

### SF0, fait le 03/12/2026 (à compiler et tester par Julien)

Trois projets (`…SortiesFabrication.Partage`, `…SortiesFabrication.Client` en WebAssembly, `…SortiesFabrication` serveur),
connexion de l'atelier (`/atelier?societe=8` → `/atelier/connexion`, profil IBM i, droit DOS600), session « atelier » d'un an,
isolation par le serveur (`RestrictionAtelier`, `PosteAtelier`), écran d'attente de la tablette et écran du PC (lien de la
tablette). Détail technique : [guide technique, tablette d'atelier](guide-technique/fondations/atelier.md).

### SF1, fait le 03/12/2026 (à compiler et tester par Julien)

Saisie commune au PC et à la tablette (`SaisieSortiesFabrication` du Partage) : OF par n° et clé ; type 1 (date, quantité,
partiel / définitif, observation ; cumul ≤ commandé + tolérance) et type 2 (une carte par article, 5 répartitions, aides « Appliquer
la date » et « Tout remplir »). Service serveur : contrôles des § 3 et 4.2 (sauf POPT01 et surplus : SF2), écritures du § 4.3 en une
transaction sous verrou PRTLCK, empreintes (sortie saisie ailleurs entre-temps : refus), valorisation SOP20, suites STOREVNAV, 9011,
TRTMSGNAV. Anomalies corrigées : A1, A2, A3 (sans objet : pas de filtre article), A4, A5. Écarts : toutes les erreurs rendues
ensemble ; répartition sans quantité ignorée ; date future refusée (DOS600). **À appliquer avant l'essai :**
`db/db2/20261203-1200_journalisation_sorties_fabrication.sql` (DOS010, AL00F, SPF010, AB0020, SYN100).

Écran (03/12, retours de Julien) : critères comme les listes des autres modules (panneau-criteres, gomme « Effacer ») ;
liste **Action** (Saisie ; Modification et Modification SSCC affichées, à venir en SF4 / SF5) ; **recherche d'OF** (⋯ du n° :
n°, client, article, type, soldés ; API `GET /api/fabrication/sorties/ofs`, 200 OF au plus) ; **choix des articles** de l'OF
(⋯ de l'article, FEN_ArticlesAB0020) ou recherche des OF de l'article si aucun OF de mise en stock n'est chargé ; saisie sur toute
la largeur, une ligne par article et par répartition, colonnes alignées sur les valeurs pour tous ; **Enregistrer** (« Valider » :
l'OF est vidé) et **Enregistrer et recharger** (« Valider et recharger »).

### SF2, fait le 03/12/2026 (à compiler et tester par Julien)

- **Production déclarée (POPT01, PTOLCQ)** : total saisi de l'article comparé à la somme PAT105F.SFQTE de l'OF et de l'article ;
  au-dessus, ou sous le pointé moins la tolérance (%), message dans « À confirmer » : **Enregistrer quand même** force (A8 :
  confirmation explicite au lieu du second clic). Rien de pointé : pas de contrôle. Type 2 seulement, comme le WinDev.
- **Surplus (POPT07)** : article qui sert une commande, dont l'entrée au dépôt principal (PSDEPP) plus le déjà sorti à ce dépôt pour
  la même commande (DOS010) dépasse l'affecté (LAQTEA). Le serveur renvoie la ventilation proposée (FEN_SaisieSurplus) : quantités
  regroupées par emplacement, au dépôt principal jusqu'au reste à affecter, le reste au dépôt de surplus (l'autre dépôt saisi s'il
  est de type S, sinon le premier dépôt de type S). Rien n'est écrit : « Appliquer cette ventilation » remplace les répartitions
  (modifiables), puis on enregistre de nouveau. Plus de deux dépôts : message à confirmer, pas de ventilation (WinDev). Pas de
  dépôt de surplus ou plus de 5 répartitions : erreur sur l'article.
- **Enchaînements (PC seulement)** : après l'enregistrement, « Saisir un BL » (dossier de l'OF) et « Saisir une facture » pour la
  fabrication client ; BL de chaque commande servie pour la mise en stock ; lien vers le dossier. **« Solder ce dossier » (DOS700)
  n'est pas repris** : le solde d'un dossier (programme de 3 000 lignes) n'existe pas encore dans NetPrint ; lot à part si voulu.
- Tests : `ReglesSortiesTests` (écart de production déclarée, surplus, ventilation).

### SF3, fait le 03/12/2026 (à compiler et tester par Julien)

Sortie automatique des caisses (DOS008.PSAUTO = O et PSTYPS renseigné), d'après ValidationCreation du WinDev :
`SortiesFabricationDb2.Caisses.cs`. Paramètres lus avec la société : PSAUTO, PSCOEF, PSTYPS, PSCMVT, PSPRA et la période ouverte
de PSTYPS (AG00F) ; caisse de l'article SPF010.AMATUC et son libellé C000F (GNOM, GFAMIL, GSSFAM).

- **Quand** : après la transaction des sorties, sous le même verrou de l'OF, dans une **seconde transaction**. En erreur (contrôle
  ou SQL), les caisses de l'article ne sortent pas et un message l'indique après l'enregistrement : **A7 gardée comme le WinDev**.
- **Contrôles** : code caisse et emballage par de l'article ; date dans la période de PSTYPS ; stock AK00F.PRQENT de la caisse au
  dépôt principal ≥ caisses du cumul des articles de la saisie ayant la même caisse ; CTRPOSSTK ; POSSTK (ignoré si la fonction
  ne répond pas : CTRPOSSTK suffit).
- **Nombre** : arrondi supérieur (quantité ÷ emballage par × PSCOEF), emballage saisi sinon celui de l'article ; par répartition
  pour les mouvements, sur le total de l'article pour la réservation (comme le WinDev).
- **Écritures** : A700F sortie (PSCMVT, PSTYPS, dépôt principal, dossier = l'OF, réservation et ligne AJ002, MVLIGB = n° de sortie
  DOS010, MVFACI = ligne A20002) ; A20002 si PSPRA = O ; AJ002 (RDQSOR, RDSOLD) ; AJ001 (RESOLD) ; puis STOREVNAV de la caisse.
  Sans réservation AJ002 : mouvement sans n° de réservation, comme le WinDev.
- **À appliquer avant l'essai :** `db/db2/20261203-1600_journalisation_caisses.sql` (AJ001, AJ002, A20002).
- Tests : `ReglesSortiesTests.Nombre_de_caisses`.

### SF4, fait le 03/12/2026 (à compiler et tester par Julien)

Modification des sorties (Action « Modification », **au bureau seulement** : aucune API, la tablette répond « au bureau »),
OF de mise en stock comme le WinDev : `ChargerModificationAsync` / `EnregistrerModificationAsync`,
`SortiesFabricationDb2.Modification.cs`.

- **Écran** : par article, une ligne par sortie DOS010 (date, quantité, dépôt, emplacement, emballage par, poids, observation,
  n° de sortie) ; quantité 0 = suppression ; sortie hors de la période de stock ouverte en lecture seule ; case « Solder
  l'article ». « Enregistrer les modifications » relit l'OF.
- **Contrôles** (sorties changées seulement ; le WinDev contrôle aussi les lignes non touchées, ce qui bloquait une ligne hors
  période) : date, période, inventaire, dépôt (quarantaine si lot bloqué), emplacement ; stock négatif quand on baisse la
  quantité ou change de dépôt / d'emplacement : AL00F.PLQENT ou AP00F.PEQTE du lot, puis CTRPOSSTK / CTRPOSEMP à la date
  d'origine. Empreintes : déjà fabriqué de l'article et sortie DOS010 relus sous verrou (changés entre-temps : refus).
- **Écritures** (une transaction) : DOS010 et entrée A700F « MS » (retrouvée par l'ancienne date, l'ancien dépôt et MVLIGB)
  mis à jour ou supprimés ; AB0020 (LAQTEF = déjà fabriqué + écart, LASOLD) ; CCQTEF ; SYN100. Puis les **caisses** (DOS008), une
  transaction par sortie : mouvement de la caisse, AJ002 / AJ001, A20002 ; contrôle CTRPOSSTK quand le nombre de caisses
  **augmente** (le WinDev le faisait quand il baisse : sens corrigé). Puis STOREVNAV (anciens et nouveaux dépôts, caisses),
  événement 9011. AL00F et TRTMSGNAV non touchés (WinDev).

### SF5, fait le 04/12/2026 (à compiler et tester par Julien)

Modification SSCC (Action « Modification SSCC », **au bureau seulement**, pas d'API), d'après FEN_ModificationSSCC (version des
11-16/11/2026) : `ChargerUnitesAsync` / `EnregistrerUnitesAsync`, `SortiesFabricationDb2.Unites.cs`.

- **Écran** : tableau des unités de l'OF (filtre article facultatif) : date et n° de la sortie, article, SSCC, quantité, statut,
  dépôt, emplacement ; case « Annuler » sur les unités fabriquées ou en stock ; quantité saisissable pour une unité à quantité
  variable (AGESTU = 2). « Enregistrer » relit l'OF.
- **Contrôles** : parcours de l'unité reconstitué (A900F, paires A700F S / E des codes CMORIG = T portant le SSCC) ; refus si
  transferts incomplets, autres mouvements sur l'unité, transfert qui ne s'enchaîne pas ou d'une autre quantité, position finale
  différente de PROD_ENTITE ; diminution : CTRPOSEMP à chaque position (un négatif après le départ de l'unité n'est pas
  imputable). Empreinte : l'unité est relue sous verrou (statut, quantité, position, sortie).
- **Écritures** (une transaction sous le verrou de l'OF) : entrée MS et DOS010 ajustées (supprimées à 0, ce qui couvre la
  suppression quand toutes les unités d'une sortie sont annulées), AB0020 (LAQTEF, LASOLD), PROD_ENTITE (remise « déclarée »,
  supprimée si quantité variable, ou nouvelle quantité), transferts A900F / A700F supprimés ou mis à la nouvelle quantité ;
  CCQTEF. Puis STOREVNAV de chaque dépôt du parcours.
- **À appliquer avant l'essai :** `db/db2/20261204-1000_journalisation_sscc.sql` (A900F ; PROD_ENTITE l'est déjà).

### Répartitions affichées d'emblée (04/12/2026, décision de Julien)

Un article stocké montre ses **5 répartitions** dès le chargement (comme les 5 zones du WinDev), dépôt et emplacement proposés
sur chacune ; un article non stocké en a une. « + Répartition » disparaît ; ✕ vide une ligne. Le serveur ignorait déjà les
répartitions sans quantité. La ventilation du surplus complète la proposition jusqu'à 5 lignes.

## 12. Questions ouvertes

*Réglées le 03/12 : connexion (un compte par opérateur, **profil IBM i**), types 1 et 2, saisie seule sur tablette, pas de
hors connexion. Les questions suivantes sont à reposer au lot qui en a besoin (Julien, 03/12).*

1. ~~Durée de la session sur la tablette~~ : **pas de déconnexion automatique** (Julien, 03/12) ; session persistante, bouton « Changer d'opérateur ».
2. **Type 1** : quelles zones saisir (DOS600 : quantité, date, observation, sans dépôt ni stock) ? À vérifier sur un dossier réel.
3. ~~PAT105F~~ : alimenté par l'**application de pointage de l'atelier** (Julien, 03/12) ; le contrôle POPT01 est repris tel quel (SF2).
4. ~~Sociétés~~ : **toutes** les sociétés utilisent les sorties de fabrication ; **1, 29 et 8** aussi sur tablette (Julien, 03/12). Toutes les options (POPT01, POPT07, PSAUTO) sont donc reprises, chacune selon le paramètre de la société.
5. ~~Anomalies~~ (Julien, 03/12) : A4 corrigée (lot puis article) ; A7 comme le WinDev ; A10 : 0, avertissement avant l'enregistrement ; A12 : tout l'OF bloqué.
