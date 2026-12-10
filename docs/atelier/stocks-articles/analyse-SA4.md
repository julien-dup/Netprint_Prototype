# Lot SA4 : sortie de stock - prépa de StocksArticles (09/12/2026)

*Plan : [plan-SA4.md](plan-SA4.md) ; analyse de la version : [analyse.md](analyse.md).*

## 1. Ce qui est livré

Fonction 3 « Sortie de stock - Prépa » (`FEN_SortieStockPrepa1` à `4`), écran `/atelier/stocks-articles/prepa`, droit
`AUTO_SORTIE_PREPA` :

1. n° d'OPR, article facultatif ;
2. lignes non livrées de l'OPR (client, date prévue, adresse de livraison, commentaires ; par ligne : article, commande, à
   préparer, préparé, stock hors dépôts surplus, en cours de fabrication, OF affectés) ; un article saisi et une seule ligne :
   passage direct ;
3. la ligne (texte de l'OPR), le stock de l'article par lot et emplacement et le total des dépôts surplus, scan des étiquettes ;
4. récapitulatif (unités, quantité à sortir), Valider ; retour aux lignes de l'OPR relues (comme le terminal).

API : `GET /api/atelier/stocks-articles/opr`, `GET …/opr/stock`, `POST …/opr/controle`, `POST …/opr/prepa`.

## 2. Socle

PPG n'a pas cette fonction (sa préparation passe par le pré-BL, lots T5-T6) : tout est dans la famille, sauf l'écriture de la
déclaration des unités pas encore fabriquées, **réutilisée** (`AtelierDb2.EcrireDeclarationAsync`, rendue appelable dans une
transaction ouverte par l'appelant) : `generePrepa` écrit pour elles ce qu'écrit `genereSortieFab` (DOS010 type « P », A700F
« MS » valorisée, AB0020, SYN100). Aides de mouvement du socle (SA3) pour le reste.

## 3. Contrôles (controleSSCC PREP, au scan et à la validation)

| Contrôle | Message |
|---|---|
| Ligne d'OPR existante, non livrée | « La ligne d'OPR n'existe plus : relisez l'OPR. » / « … est déjà livrée. » |
| Unité existante | « L'unité … n'existe pas. » |
| Statut 0, 1 ou 2 | « L'unité … est déjà en préparation ou conditionnée ou expédiée. » |
| DLU du lot (AL00F.PLDLU) non dépassée | « L'unité … a une DLU dépassée (jj/mm/aaaa). » |
| Article et indice de la ligne (**ajout**) | « L'unité … n'est pas de l'article de la ligne (…). » |
| Statut 0 : ligne AB0020 de l'article pour la commande de l'OPR | « Incohérence entre Commande OF et Article. » |

Étiquette (tablette) : l'article doit être celui de la ligne (« Code barre incorrect : l'article ne correspond pas. »), SSCC de
18 ; un SSCC seul est accepté.

## 4. Écritures (generePrepa)

Une transaction, sous le verrou PRTLCK « DOSSIER » de chaque OF dont des unités sont déclarées :

1. `OPR015.ODQPREP` += somme des unités relues (le PHP prenait la quantité envoyée par le terminal) ;
2. unités fabriquées : A900F « TE » vers `EMPLPREPA` (dépôt principal) ; hors dépôt principal : A700F `MVTTRANSFERT` S / E ;
3. unités à fabriquer, par OF et article : déclaration du socle sur la ligne AB0020 de la commande (dépôt principal, `EMPLPREPA`,
   non soldé) ;
4. PROD_ENTITE : statut 3, dépôt principal, `EMPLPREPA`, OPR et ligne d'OPR, opérateur de sortie (et de mise en stock pour les
   déclarées). Après : STOREVNAV des dépôts touchés.

## 5. Écarts au PHP et au terminal

1. Un A900F par unité, SSCC en observation (le PHP : un par article / OF / emplacement, sans observation) : même total.
2. Contrôles refaits à la validation, unités relues et verrouillées ; contrôle de l'article de la ligne par le serveur.
3. La quantité préparée est la somme relue des unités.
4. Commentaires de l'OPR et texte de la ligne affichés dans l'écran (pas de fenêtres surgissantes).
5. Au plus 100 unités par préparation (garde technique).

## 6. Paramètres

`DEPOTPRINCIPAL` (1), `EMPLPREPA` (PRINTOR `emplacementPrepa=PREPA` = défaut de SAASPARDEF), `TYPESTOCKPF`, `MVTTRANSFERT` (TR).
Rien de nouveau à saisir pour la société 8.

## 7. Essais

- Tests : `ReglesPrepaTests` (adresse de livraison, textes, statuts, DLU, article), `ReglesCodeBarreTests` (l'article compte,
  pas l'OF), `ReglesDeclarationTests` (socle, inchangé).
- Parcours Playwright : `Atelier.StocksArticlesTests.La_prepa_refuse_un_opr_inexistant` (lecture seule).
- Sur la tablette de la société 8 (VM), à faire : OPR à plusieurs lignes, préparation d'une unité en stock, d'une unité d'un
  autre dépôt (A700F TR), d'une unité pas encore fabriquée (DOS010, AB0020, statut 3) ; DLU dépassée ; vérifier OPR015.ODQPREP,
  puis le conditionnement (SA5) de ces unités.
