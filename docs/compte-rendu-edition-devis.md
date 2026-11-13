# Édition récapitulative du devis sans l'AS400 : analyse (13/11/2026)

*Analyse avant code. Décisions de Julien du 13/11 : montants enregistrés, présentation moderne, toutes les sections reprises.*

## 1. Aujourd'hui

Le bouton « 🖨 Récapitulatif » (liste et fiche du devis) appelle l'IBM i :

```
ComplementsDevisDb2.EditerRecapitulatifAsync
  → CALL QSYS2.QCMDEXC('CALL PGM(NP11P/DEV100NAV) PARM(soc devis vers hypo type 000000)')
      DEV100NAV (CL) → DEV100NA2 (CL, OS ≥ 6)
        OVRPRTF DEV100P3 → AFPDS, TOSTMF(/home/pdf/temp/DEVIS<soc><devis><vers><hypo>.PDF), WSCST(*PDF)
        CALL DEV100P2 (RPG, 4 559 lignes, « EDITION RECAP D'UN DEVIS »)
  → relecture du PDF par QSYS2.IFS_READ_BINARY
```

- `PMAIL = 'O'` (posé par DEV100NA2) force l'impression laser : seuls les formats **DEV10Bxx** du fichier
  d'impression **DEV100P3** (2 337 lignes de DDS, positions en pouces, 50 formats) produisent le PDF. Les formats
  DEV100xx (DEV100P2, impression 5250 « Ptyp = 1 ») ne sont pas concernés.
- Libellés en français, codés en dur (DS `DSTIT`, `DSEDT`…) : pas de traduction.
- Un seul appel externe : `STO141B` (dans CALNTR). Un curseur SQL (dossiers précédents de type 2).

## 2. Ce que DEV100P2 imprime, dans l'ordre

| # | Section (formats DEV100P3) | Source | Calcul propre à l'édition |
|---|---|---|---|
| 1 | **En-tête** (B01) : n° du devis et date, client (AA0003) ou prospect (AX00), désignation, quantité, format fini / ouvert, 3ᵉ cote, profil, date et heure d'édition, fabricant, société, norme, catégorie / sous-catégorie, dossier précédent, réf. imprimé, modèle, enseigne (PRT320), contact (PRT051, D5000F.DECONT), téléphone, e-mail, représentant (B000), conditions de règlement, étude (ETU010) | D5000F, D50002 | aucun |
| 2 | **Outils** (B01B) : outils de découpe par élément | D6001C | aucun |
| 3 | **Texte libre** de l'en-tête et des éléments (B57, B58) | D50004, D60004 | aucun |
| 4 | **Papiers** (B02, B03 / B31 selon `*IN06`, B32, B04) : par élément, sorte, sous-sorte, grammage, couleur, provenance, format, tirage, poses, nb éléments, épaisseur, pages, couleurs recto / verso / basculées, gâches, feuilles de tirage, mètres, poids, prix et unité d'achat, valeur et mille + ; légende des sortes (TPOPT1 pos. 11) ; poids unitaire et poids papier, total papier | D60001 | **CALNTR** (feuilles, mètres, valeur papier) et **CALpdsu / SPFMOU** (poids, format ouvert, AA0001) : déjà portés dans le moteur |
| 5 | **Matières** (B05, B06, B36) : désignation, quantité, PU, valeur, mille + | D60002 type M | mille + = valeur / quantité × DDRSM2 |
| 6 | **Ateliers** (B07, B070, B08, B09, B090, B10, B88 à B90) : section / opération, base, temps, cadence, diviseur, taux horaire (DDPRMO + DDPRMA), résultat, valeur, mille + ; totaux par section (fixe / variable, heures), par atelier | D60002 type O, règles AA000E | `WDTOT` = base × nbr × qté × temps / cadence / diviseur ; deux présentations selon AA0002.TPOPT1 pos. 6 (`erecap`) : par section (normale) ou par élément (D60002L4) |
| 7 | **Sous-traitance** (B11, B12, B33) : fournisseur (B500), quantité, prix fixe + proportionnel, valeur, mille + | D60002 type S | idem matières |
| 8 | **Livraison** (B13) : « Liv en n fois / n lieux (départements) », facturé, port (F / D / A), tous les n mois, poids total / par livraison, valeur du transport | D50001 | cumul DEMTP1, DEPDSL × DEFRAC |
| 9 | **Pied** méthodes A et C (B15, B15A, B15B) ou B (B16, B16A, B16B) selon AA000Z.CFTYPE | D5000F | PRA, frais de stockage / financiers / manutention, majorations (dont **SPCMAJ** : majoration quantité juste, DEOPT1), frais généraux et commerciaux, honoraires ; montant et % de valeur ajoutée ; PR total ; PV mini / conseillé / remis ; prix à l'unité de vente (SPCNVU / SPCNVT) ; coefficients PV / PR ; markup et « prix de cession » (OP15) |
| 10 | **Euro / franc** (B50) : seulement si la monnaie du devis (DEMON) ≠ celle de la société | D5000F | conversion EURO / FRANC |
| 11 | **Récapitulatif par cahier** (B17, B18) si AA000Y.PGRECA = O | | |
| 12 | **Récapitulatif total** (B20, B21, B25) si AA000Y.PGSTOT = O : par code de regroupement (table ST, AA0081), frais fixes, variables, total, mille + | D60002 | cumul par code GTOT / RSTOT / HSTOT |
| 13 | **Dossiers précédents** (B22, B23) : chaîne des commandes précédentes (AB001, 50 au plus), date, dossier, modèle, désignation, quantité, prix ; pour une commande de type 2, lignes NEG100 cumulées (SQL) | AB001, AB0020, NEG100 | |
| 14 | **Frais annexes** (B26 à B29) : article, désignation, quantité, PU, PCM, PV, total | D50005 | |
| 15 | **Dorure** (DOS51005 à 14) si AA000Y.PGDEVT pos. 5 = O : laize, matière, rouleaux, m², avance, métrage | D60002 type M + E300F (code D) + C000F | nombre de bobines |

Saut de page géré à la main (`lig > 11` pouces) avec « A suivre » / « Suite devis … » : QuestPDF le fera seul.

## 3. Ce que le prototype a déjà

- **Lecture du devis** : `ChargementDevisDb2` (D5000F, D60001, D60002, D6001C, D50001, D50002…), `ConsultationDevisDb2`,
  `ComplementsDevisDb2` (sous-totaux, tableau des prix), `DecompositionDevisDb2`.
- **Moteur** (`Ventes/Moteur/`) : CALNTR, format ouvert, poids, conversions d'unité : à réutiliser pour la section papier.
- **Socle Documents (QuestPDF)** et modèles : `Ventes/Impressions/DocumentArc.cs`, `DocumentProforma.cs`,
  `Facturation/Impressions/DocumentFacture.cs`.
- **Point d'entrée** : `GET api/ventes/devis/{n}/{v}/{h}/{type}/recapitulatif` (VentesModule.cs) et
  `ComplementsDevisService` (R12) : seule la source du PDF change, les boutons restent.

## 4. Découpage proposé

| Lot | Contenu |
|---|---|
| **R1** | Lecture « récapitulatif » (`RecapitulatifDevisDb2` : en-tête, client / prospect, libellés, outils, textes, éléments), document QuestPDF `DocumentRecapDevis` : en-tête, outils, textes libres, **papiers** (CALNTR et poids par le moteur), matières. Le bouton passe au PDF natif. |
| **R2** | Ateliers (deux présentations : par section et par élément), sous-traitance, livraison. |
| **R3** | Pied A / C et B (frais, VA, coefficients, markup, prix de cession, majoration quantité juste), euro / franc, récapitulatif par cahier et récapitulatif total. |
| **R4** | Dossiers précédents, frais annexes, dorure. Comparaison avec les PDF de l'AS400 sur des devis réels (sociétés 55, 8…), retrait de DEV100NAV et de la lecture IFS. |

Chaque lot : tests sur les règles de calcul propres à l'édition (mille +, VA, coefficients, conversions UV, temps
d'atelier), compte rendu court.

## 5. Points à vérifier pendant le développement

- Lien avec les **écarts de la recette** (devis 14119/0/1) : le « PDF » de la recette est ce récapitulatif. P2 additionne
  la valeur du transport D50001 (DEMTP1) au total servant au calcul de la valeur ajoutée et l'imprime dans la section
  livraison ; à confronter aux 478,31 / 158,00 relevés.
- Papier : P2 recalcule feuilles et poids (CALNTR / CALpdsu) au lieu de relire D60002 : les arrondis de surface et de
  poids relevés en recette (papier CAL, acétate) peuvent venir de là.
- `STO141B` appelé par CALNTR : voir s'il est déjà porté dans le moteur.
- Paramètres qui changent l'édition : AA000Y.PGDEVT (pos. 5 dorure), PGRECA, PGSTOT ; AA0002.TPOPT1 (pos. 6 présentation
  par élément, pos. 11 légende des sortes, 3ᵉ cote) ; AA000Z.CFTYPE (méthode B / E) ; AA0007.SOP15 (prix de cession).

## 6. Références

PDF produits par l'AS400 (DEV100P3), dans `C:\SAAS\_claude\edition-devis\` :
- `recap-04201-1-7-dorure.pdf` : BACCARAT, 4 éléments, dossiers précédents. Pas de chapitre « Dorure » : la société n'a
  pas l'option PGDEVT pos. 5 (les opérations de dorure sont en ateliers).
- `recap-15417-0-9-sous-traitance.pdf` : DIOR, sous-traitance, transport, « autres majorations », prix au mille.

## 7. Lot R1 (13/11) : en-tête, outils, textes, papiers, matières

- Accès : `GET /api/ventes/devis/{n}/{v}/{h}/{type}/recapitulatif?natif=true` (sans `natif`, toujours DEV100NAV).
  Les boutons ne changent qu'au lot R4.
- Fichiers : `Donnees/ComplementsDevisDb2.Recapitulatif.cs` (lectures), `Services/RecapitulatifDevis.cs` (règles de
  DEV100P2 et modèle), `Impressions/DocumentRecapDevis.cs` (QuestPDF), `IComplementsDevis.EditerRecapitulatifNatifAsync`.
- Papier : CALNTR **de DEV100P2** (différent de celui de DEV100) : tours relus (DDNTR, DDNTRG, DDNTRM, DDNML), poids d'un
  tour au format papier × (1 + TPMACU %), unités de conditionnement ou bobines entières, valeur en unité d'achat par la
  conversion STO141B du moteur. Tests sur les éléments 1, 3 et 4 du 04201/1/7 et l'élément 1 du 15417/0/9 : feuilles,
  poids, coût et mille + identiques au PDF de l'AS400.
- Poids unitaire : format ouvert × grammage × quantité × nombre d'éléments (CALpdsu), format ouvert calculé par le type
  de pli (SPFMOU, moteur) pour un produit plat sans format ouvert.
- Matières : une ligne par atelier et référence (D60002L3), mille + = valeur / quantité × DDRSMP / 100.
- **Écart volontaire** : la nature affichée dans la légende des sortes est celle de la sorte (AE0004.TNATSU). DEV100P2
  la prend dans un tableau rempli dans l'ordre d'apparition des natures, qui peut ne pas correspondre à la sorte.
- **Validé par Julien le 13/11** sur 04201/1/7 (société 29, GRAPHIDECOR) et 15417/0/9 (PRINTOR). Le 04201/1/7 n'a plus
  qu'une matière aujourd'hui (l'AS400 aussi) : le PDF de référence date de 2024. Colonnes des papiers élargies (couleur
  sur 3 caractères).
