# Lot SA3 : mises en stock et transferts de StocksArticles (09/12/2026)

*Plan : [plan-SA3.md](plan-SA3.md) ; analyse de la version : [analyse.md](analyse.md).*

## 1. Ce qui est livré

| Fonction | Écran | Contrôle au scan (controleSSCC) | Écriture |
|---|---|---|---|
| 2 Mise en stock magasin (`/atelier/stocks-articles/mise-en-stock`) | emplacement → scan des unités → Valider | MSP : fabriquée, pas déjà dans l'emplacement, statut 1 / 2 / 3 | rangement du socle (`genereTransfertEmplacement`) |
| 4 Mise en stock surplus (`…/mise-en-stock-surplus`) | idem | MSS : fabriquée, statut 1 / 2 | transfert de dépôt de la famille vers `DEPOTSURPLUS` |
| 5 Transfert surplus (`…/transfert-surplus`) | idem | SVM : au dépôt surplus, fabriquée, statut 1 / 2 | transfert de dépôt de la famille vers `DEPOTPRINCIPAL` |
| 6 Transfert total d'un emplacement (`…/transfert-emplacement`) | origine + destination → unités de l'origine (retrait possible) → Valider | aucun ; chaque unité doit être encore dans l'origine | rangement du socle |

Fonctions 2, 4, 5 : un composant d'écran commun (`EcranMouvementUnites`, paramètre : type de contrôle). Étiquettes : seul le SSCC
compte (longueur 18, unicité ; `ReglesCodeBarre.RefusSscc`), comme le terminal ; un SSCC seul est accepté (9 caractères : partie
fixe). API : `POST /api/atelier/stocks-articles/mouvement/controle`, `POST …/mouvement`, `GET …/emplacement/unites`,
`POST …/transfert-emplacement`. Droits : `AUTO_MISE_EN_STOCK`, `AUTO_MISE_EN_STOCK_SURPLUS`, `AUTO_TRANSFERT_SURPLUS`,
`AUTO_TRANSFERT_EMPLACEMENT`.

## 2. Ce qui est remonté au socle

| Quoi | Pourquoi |
|---|---|
| Emplacement (`EmplacementAtelier`, `IAtelier.EmplacementAsync`, `/api/atelier/stock/emplacement`, même adresse pour PPG ; mise en forme `ReglesConsultationCommunes.FormaterEmplacement`) | Même service PHP `emplacement/{code}` dans les deux terminaux |
| Rangement (`AtelierDb2.RangerAsync`) et recalcul (`RecalculerStocksAsync`) | `GRAStockageKimmel` (PPG) et `genereTransfertEmplacement` (StocksArticles) : mêmes écritures |
| Contrôle des statuts à l'écriture (`ReglesMouvementsCommuns.RefusStatut` : 1 à 4) | `controleStatutsSSCC` identique dans les deux PHP |
| Aides des familles (`TransactionAsync`, `UnitesMouvementAsync`, `ExigerToutes`, `FamilleAsync`, `InsererA900Async`, `InsererTransfertA700Async`) | Utilisées par les écritures des deux familles |

Reste dans la famille : le transfert de dépôt `genereTransfertDepot` (`StocksArticlesDb2.TransfererDepotAsync`), différent de
celui de PPG (`APGenereTransfertDepotDetail` : emplacement par défaut du dépôt, dépôts globaux, pas d'emplacement scanné).

## 3. Écritures

- **Rangement** (2, 6) : A900F « TE » (emplacement d'origine → destination) ; PROD_ENTITE : emplacement, statut 2, OPR détaché,
  opérateur de mise en stock ; unité en prépa : `OPR015.ODQPREP` diminuée.
- **Transfert de dépôt** (4, 5) : unité d'un autre dépôt : A700F `MVTTRANSFERT` S (dépôt et emplacement d'origine) et E
  (destination, emplacement scanné), SSCC en observation, SYN100 « TD » si l'OF est synchronisé (`AB001.CCOP11 = O`) ; unité déjà
  au dépôt de destination : A900F « TE » seulement (comme le PHP) ; PROD_ENTITE : dépôt, emplacement, statut 2.
- Une transaction par validation, unités relues et verrouillées ; STOREVNAV de chaque dépôt et article touchés après la validation.

## 4. Écarts au PHP et au terminal

1. **Contrôles refaits à la validation** (le PHP ne revérifiait que les statuts 1 à 4).
2. **Fonction 6** : emplacement d'origine **exact** (le PHP prenait les emplacements qui commencent par la saisie) ; une unité
   déplacée entre-temps est refusée ; plus de 100 unités : refus (transférer par la fonction 2).
3. **Dépôt principal de la fonction 5** : paramètre `DEPOTPRINCIPAL` (le terminal prenait `STO005.PSDEPP` renvoyé par
   `emplacement/{code}`). PRINTOR : `depotPrincipal=1`, défaut de SAASPARDEF : **vérifier que PSDEPP vaut 1** pour la société 8.
4. Au plus 100 unités par opération (garde technique).
5. Pas de contrôle du dépôt de l'emplacement scanné (comme le PHP).

## 5. Paramètres

`TYPESTOCKPF`, `DEPOTPRINCIPAL` (1), `DEPOTSURPLUS` (PRINTOR : 2), `MVTTRANSFERT` (société 8 : TR, SQL du lot SA1),
`PARTIEFIXESSCC`. Rien de nouveau à saisir si `DEPOTSURPLUS` vaut 2 pour la société 8 (défaut de SAASPARDEF à vérifier).

## 6. Essais

- Tests : `ReglesMouvementsStocksTests` (MSP, MSS, SVM, droits, même dépôt), `ReglesCodeBarreTests` (SSCC seul compte),
  `MouvementsCommunsTests` (statuts 1 à 4), `ConsultationsCommunesTests` (mise en forme de l'emplacement), tests PPG inchangés.
- Parcours Playwright : `Atelier.StocksArticlesTests.Les_mouvements_refusent_un_emplacement_inexistant` (lecture seule).
- Sur la tablette de la société 8 (VM), à faire : mise en stock d'une unité fabriquée puis d'une unité en prépa (OPR015),
  unité déjà dans l'emplacement ; mise en stock surplus puis retour au dépôt principal (A700F TR S / E, SYN100 si OF
  synchronisé, stock des deux dépôts) ; transfert total d'un emplacement avec une unité retirée ; PPG : stockage et rangement
  Kimmel inchangés.
