# Application tablette « ProduisFinisCFP » : analyse (11/12/2026)

*Lot CF0, sans code. Sources : projet WinDev Mobile `C:\Mes Projets Mobile\ProduisFinisCFP` comparé fenêtre par fenêtre à
`ProduitsFinisPPG` ; serveur `rest_netprintGRA` (le même que GraphiDecor : `articles_controllerGRA.php` puis
`articles_controllerCFP.php`, chargé en dernier, et sa documentation `API_DOCUMENTATION_CFP.md`) ; `custom.ini` de production de
CFP (`customCFP.ini`, fourni par Julien le 11/12). *(supposé)* = déduit, non vérifié.*

Contexte : cinquième version de tablette SSCC, troisième de la **famille Produits finis** après PPG et GraphiDecor
([analyse GraphiDecor](analyse-graphidecor.md)). Société **20 (COFFRET PACK)**, code de version `CFP` (conception § 6.4).
La société 20 n'est pas encore dans la base de recette.

## 1. En bref

- **Même menu que PPG et GraphiDecor** (19 boutons, mêmes droits, mêmes fonctions jamais affichées : 12, 16 et 19) et même serveur que GraphiDecor : pour tout ce qui n'est pas l'expédition, **CFP se comporte comme
  GraphiDecor** (déclaration au dépôt de la tablette, contrôle des dépôts au stockage).
- **L'expédition (fonctions 9, 10, 11) est un autre métier** : chez PPG et GraphiDecor, le pré-BL arrive avec ses palettes
  prévues, que l'on pointe ; chez CFP, l'opérateur **prépare chaque ligne du pré-BL** en choisissant les palettes (du bon
  article, lot et dépôt), les range sur des **palettes d'expédition** (« pré-BL-n° »), fait du picking vers elles, **clôture la
  préparation de chaque ligne**, et le chargement ne voit que les palettes des lignes clôturées. Le serveur a pour cela 11
  services propres (`CFPpreBL`, `CFPdetailPrepa`, `CFPpreBLPointePalette`, `CFPdepointePalette`, `CFPpreBLPalettePicking`,
  `CFPpreBLPalettesExpe`, `CFPcloturePrepa`, `CFPdecloturePrepa`, `CFPlistePalettes`, `CFPediteFicheExpedition`,
  `CFPcontroleSSCC` avec ses types `PREPA` et `EXP`).
- **Quatre fenêtres sont au format binaire** (ancien format WinDev, illisible hors de WinDev) : `FEN_PreBL2` (écran
  principal de la préparation), `FEN_PrepaPicking1` (début du picking), `FEN_MiseEnStockSurplus2`, `FI_Destockage0`. Les deux
  premières sont au cœur de l'expédition de CFP.

## 2. Écarts de la tablette (WinDev)

Hors contrôles réseau, noms d'adresses et ajouts de `SansEspace` dans les adresses :

| Fonction | Fenêtres | CFP |
|---|---|---|
| 1 Déclaration de fabrication | DeclarationFab2 | Dépôt de réception de la tablette, comme GraphiDecor |
| 5 Stockage | StockageKimmel2 | Unité exigée dans les dépôts de la tablette, comme GraphiDecor |
| 9 Prépa | PreBL1 → **PreBL2 (binaire)** → Prepa → Prepa2 ; PreBL5, PreBL3 | Pré-BL lu par `CFPpreBL` (lignes à préparer) ; par ligne : scan des palettes (`CFPcontroleSSCC`, type `PREPA` : en stock, du bon article, indice, lot et dépôt de la ligne EXP516), pointage (`CFPpreBLPointePalette`), dépointage (`CFPdepointePalette`), détail de la ligne (`CFPdetailPrepa`), clôture et déclôture de la ligne (`CFPcloturePrepa`, `CFPdecloturePrepa`) ; fiche d'expédition (`CFPediteFicheExpedition`, sans dépôt) |
| 10 Picking prépa | **PrepaPicking1 (binaire)** → PrepaPicking2 → PrepaPicking3 | Prélèvement sur une palette vers une **palette d'expédition** « pré-BL-n° » (`CFPpreBLPalettePicking`, palette `PICK`), contenu de la palette d'expédition (`CFPpreBLPalettesExpe`) |
| 11 Chargement | ChargementExpedition1 à 3 | Palettes des lignes clôturées (`CFPlistePalettes`) ; scan par SSCC **ou par n° de palette d'expédition** « pré-BL-n° » (`CFPcontroleSSCC`, type `EXP`) ; expédition (`preBLExpediePalette`, commun) ; pas de bouton « Fiche expé » |

## 3. Écarts du serveur

- **Hors expédition** : le serveur est celui de GraphiDecor ([analyse GD0](analyse-graphidecor.md) § 3). La classe CFP,
  chargée en dernier, remplace aussi pour les deux sociétés `APGenereEntreeSimple` (numérotation des palettes) et
  `GRAediteEtiquetteSSCC` (non appelé par GraphiDecor).
- **Expédition** : nouveaux services (§ 1). Tables : `EXP516` (lignes du pré-BL : article, indice, lot, dépôt, `DCLOTU` =
  préparation clôturée), `EXP517` (palettes pointées, **insérées** par le pointage au lieu d'être prévues), `EXP509` (`HENBL` =
  E dès le premier pointage), `PROD_ENTITE` (statut 3, emplacement du pré-BL ; palette de picking `TYPE_PALETTE` = PICK, rattachée
  à sa palette d'expédition par `NUMERO_COLISAGE`), `A900F` (transferts, supprimés au dépointage d'une palette de picking).

## 4. Paramètres de la société 20

`customCFP.ini` (production ; une clé donnée deux fois prend sa dernière valeur, comme le fait PHP) comparé aux défauts :

| custom.ini | Clé `ATELIER` | CFP (20) | Défaut | À saisir |
|---|---|---|---|---|
| `depotPrincipal` / `depotSurplus` | `DEPOTPRINCIPAL` / `DEPOTSURPLUS` | 1 / 2 | 1 / 2 | non |
| `depotsDeprecies` | `DEPOTSDEPRECIES` | 4 | 4 | non |
| `emplacementMS` | `EMPLMS` | **00** | 888 | **oui** |
| `emplacementPrepa` | `EMPLPREPA` | **CHARGE** | PREPA | **oui** |
| `emplacementPREBL` | `EMPLPREBL` | **PREPA** | DESTOCK | **oui** |
| `emplacementTransit` / `emplacementDestockage` | `EMPLTRANSIT` / `EMPLDESTOCK` | TRANSIT / DESTOCK | idem | non |
| `typeStockPF` | `TYPESTOCKPF` | P1 | P1 | non |
| `partieFixeSSCC` | `PARTIEFIXESSCC` | **370085210** | (vide) | **oui** |
| `mouvementTransfert` / `mouvementTransfertLog` | `MVTTRANSFERT` / `MVTTRANSFERTLOG` | **TR / TR** | TD / TK | **oui** |
| `mouvementPrepa` | `MVTPREPA` | **SP** | TP | **oui** |
| `mouvementEntreeSimple` | `MVTENTREESIMPLE` | ES | ES | non |
| `nomSociete` / `villeSociete` | — | COFFRET PACK / L AIGLE | | (étiquettes carton, non utilisées) |
| — | `VERSIONS` | `CFP` | (vide) | **oui** |

Pas de dépôts Kimmel ni de dépôt principal payé dans le `custom.ini` : défauts gardés *(supposé : pas de Kimmel chez CFP)*.
Dépôts de réception : 1 (non payé) et 3 (payé) ; profil d'impression : login de l'opérateur ([CF1 § 2](analyse-CF1.md)).

## 5. Lots proposés

| Lot | Contenu |
|---|---|
| **CF1** Version ✅ 11/12 ([détail](analyse-CF1.md)) | Version `CFP` (menu de PPG) ; particularités de GraphiDecor (déclaration et stockage aux dépôts de la tablette) ; paramètres de la société 20 ; fonctions 9, 10, 11 en « bientôt » tant que CF2 et CF3 ne sont pas faits |
| **CF2** Prépa CFP ✅ 11/12 ([détail](analyse-CF2.md)) | Fonction 9 telle que la tablette la fait (`FEN_PreBL1`, `FEN_PreBL2`) : saisie du n° de pré-BL, puis liste de ses lignes en lecture (article, réf. client, quantités attendue et préparée, palettes complètes et incomplètes ; service `CFPpreBL`). Écran propre à la version (`/atelier/produits-finis/cfp/…`, `ExigerVersion("CFP")`) |
| **CF3** Picking CFP ✅ 11/12 ([détail](analyse-CF3.md)) | Fonction 10 : palettes d'expédition « pré-BL-n° », picking vers elles (contrôle `PREPI`, `CFPpreBLPalettePicking`) |
| **CF4** Chargement CFP | Fonction 11 : palettes des lignes clôturées (`CFPlistePalettes`), pointage d'une palette (`preBLPointePalette`), chargement (contrôle `EXP` par SSCC ou par palette d'expédition, `preBLExpediePalette`) |

## 6. Mise à jour du 11/12 : fenêtres relues en texte

Julien a réenregistré les fenêtres binaires en texte (`FI_Destockage0` reste binaire). Relecture : **l'expédition de CFP n'est
pas finie dans le WinDev**. `FEN_PreBL2` (préparation) liste les lignes du pré-BL (article, réf. client, quantités attendue et
préparée, palettes complètes et incomplètes) sans action dessus ; `FEN_Prepa` (scan des palettes d'une ligne, contrôle
`PREPA`) et `FEN_Prepa2` (pointage) ne sont ouvertes par aucune fenêtre ; aucun écran n'appelle `CFPdetailPrepa`,
`CFPcloturePrepa`, `CFPdecloturePrepa`, `CFPdepointePalette` ni `CFPediteFicheExpedition`. Le picking (`FEN_PrepaPicking1` à 3)
et le chargement (`FEN_ChargementExpedition1` à 3) sont, eux, reliés.

**Décision de Julien (11/12)** : ne pas tenir compte de `FEN_Prepa` et `FEN_Prepa2`, ni des services qu'aucun écran n'appelle.
La reprise suit ce que fait la tablette : fonction 9 = consultation des lignes du pré-BL (CF2), fonctions 10 et 11 = picking et
chargement (CF3, puis CF4 pour le chargement).

## 7. Points ouverts (Julien)

1. ~~Expédition de CFP~~ : on suit la tablette, sans `FEN_Prepa` ni `FEN_Prepa2` (11/12, § 6).
2. ~~Fenêtres binaires~~ : réenregistrées en texte (11/12). ~~Priorité~~ : CFP maintenant (11/12). ~~Code PHP~~ :
   `rest_netprintGRA` = production (11/12).
3. ~~Dépôts de réception~~ : 1 (non payé) et 3 (payé), donnés par Julien (11/12). ~~Profil d'impression~~ : login de
   l'opérateur, comme le WinDev ([CF1 § 2](analyse-CF1.md)).
