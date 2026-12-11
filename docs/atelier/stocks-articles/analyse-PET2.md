# StocksArticles PETREL, lot PET2 : cartons de PETREL (11/12/2026)

*Suite du [lot PET1](analyse-PET1.md) ; écarts relevés dans l'[analyse PET0](analyse-petrel.md) § 2 et § 3 (fonction 7,
Conditionner).* PETREL type ses cartons, peut conditionner sur palette, se voit proposer le poids, et son étiquette de contenu
porte la référence propre au client.

## 1. Ce qui est fait

| Point | Réalisation | Source PETREL |
|---|---|---|
| Nouveau carton | Choix du type avant la création : un bouton par matière de la société dont `C000F.GSTAT3 = 'CAR'`, plus « AUCUN » en dernier ; « (palette) » après la désignation d'une palette. Type écrit dans `PROD_COLISAGE.MATIERE_CARTON` (0 = aucun) ; un type absent de la liste est refusé | `FEN_ChoixTypeCarton`, `PETgetMatieresCarton`, `PETajouteCarton` |
| Liste des cartons | Type du carton, « palette » (`C000F.GTYPEMB = '2'`), hauteur de la palette une fois clôturée | `PETgetOpr` (colis) |
| Clôture | Poids **proposé**, modifiable : pour chaque unité, quantité × `SPF010.APDSU` / `SPF010.AEMBP` (0 si le conditionnement est nul), plus le poids à vide du type (`C000F.GPDSUN`), au gramme près. Pour une palette, **hauteur obligatoire**, écrite dans `HAUTEUR_PALETTE` (0 pour un carton ; remise à 0 à la réouverture) | `FEN_ConditionnementUnites5`, `calculePoidsCarton`, `clotureCarton` |
| Étiquette de contenu | Référence propre au client de l'OF (`SPF022.ARREF`, article + client) à la place de la réf. imprimé quand elle existe ; **unité de vente** (`SPF010.AUNITE`) après la quantité | `editeEtiquetteCarton` de PETREL |

Pour toutes les versions, la quantité de l'étiquette de contenu garde maintenant ses décimales quand elle n'est pas entière
(le PHP l'affichait telle quelle) ; une quantité entière s'affiche sans décimales, comme avant.

## 2. Comment

Comme au lot PET1, ce sont des **particularités de la version** (`IParticularitesStocks`) : `TypesCarton` et
`EtiquetteRefClient`, à oui pour PETREL (`Versions/Pet/ParticularitesPet.cs`), à non pour StocksArticles. L'écran de
conditionnement de la famille sait les afficher : le serveur lui dit si la version type ses cartons
(`ConditionnementOpr.TypesCarton`). C'est plus simple qu'un écran propre à PETREL (proposition de l'analyse PET0, § 5) : les
deux écrans auraient été identiques à trois zones près. StocksArticles (PRINTOR) ne change pas : ni liste de types, ni poids
proposé, ni hauteur, et ses écritures sont celles d'avant (`MATIERE_CARTON` et `HAUTEUR_PALETTE` ne sont écrites que pour
une version à cartons typés).

API de la famille : `GET /cartons/types`, `GET /carton/poids?opr=&carton=` ; `POST /carton/nouveau` reçoit le type
(`NouveauCarton`), `POST /carton/cloture` la hauteur (`ClotureCarton.HauteurPalette`).

## 3. Tests

- `ReglesConditionnementTests` : poids proposé (unités, conditionnement nul, carton vide), hauteur exigée pour une palette,
  désignation du type, palette.
- `EtiquettesCartonTests` : référence client et unité de vente sur l'étiquette de contenu de PETREL ; inchangée sans.
- `ParticularitesStocksTests` : `TypesCarton` et `EtiquetteRefClient` à oui pour PETREL seulement.

## 4. À vérifier sur la base de recette

Colonnes lues ou écrites, reprises des requêtes du PHP de PETREL : `C000F.GSTAT3`, `GTYPEMB`, `GPDSUN` ;
`SPF010.APDSU`, `AEMBP`, `AUNITE` ; `SPF022.ARREF` (clé `RSOC`, `AARTIC`, `AINDIC`, `ARGEN`, `ARCLI`) ;
`PROD_COLISAGE.MATIERE_CARTON`, `HAUTEUR_PALETTE`. Essai : société 31, Conditionner, nouveau carton (liste des types), carton
d'une palette clôturé avec poids proposé et hauteur, étiquette de contenu.
