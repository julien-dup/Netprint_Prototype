# Atelier « Produits finis » — lot T2 : consultations

Fonctions 14 « Consultation d'une référence » et 15 « Consultation d'un emplacement » (droit `AUTO_CONSULTATION`), et
réédition de l'étiquette SSCC depuis « Informations unité » (fonction 13, livrée au lot T0). Lecture seule, sauf l'appel
d'impression. Sources : écrans FEN_EmplacementReference1 à 3, FEN_ConsultationEmplacement1 et 2, FEN_InformationsUnite2 de
ProduitsFinisPPG ; PHP rest_netprint (copie du 07/12 dans `C:\SAAS\Outils\rest_netprint_PHP_Doc`) :
`ArticlesController::getEmplacementsArticle`, `ArticlesControllerGRAPPG::getUnitesEmplacements` (la route GRAPPG, ajoutée
après, remplace celle d'ArticlesController) et `GRAediteEtiquetteSSCC`.

## 1. Consultation d'une référence (`/atelier/produits-finis/reference`)

1. Saisie ou scan de la référence ; à 15 caractères, recherche aussitôt (comme le terminal).
2. L'article (désignation, réf. imprimé, mot directeur du client) et son stock **produits finis** (type de stock
   `TYPESTOCKPF`) par **OF, dépôt, emplacement** : quantité en stock (`AP00F.PEQTE`), nombre d'unités ; total. Filtre
   Magasin (dépôt `DEPOTPRINCIPAL`) / Surplus (`DEPOTSURPLUS`) / Tous, comme les boutons du terminal.
3. Une ligne touchée : ses unités (SSCC, quantité, date de fabrication, groupage, conditionnement final) ; une unité touchée
   ouvre sa fiche (« Informations unité », `?sscc=`).

Requêtes : lignes AP00F (`PEREF` = article, `PETSTO` = type de stock, `PEQTE > 0`) jointes aux unités de PROD_ENTITE du même
lot (`DIGITS(NUMERO_OF) CONCAT CLE_OF = PELOT`), dépôt, article, indice, emplacement, **en stock** ; puis les unités de
l'article en une requête (le PHP en faisait une par ligne), rattachées par dépôt, emplacement, OF, clé et **indice**.

Rien : « Article inexistant ou non trouvé en stock. »

## 2. Consultation d'un emplacement (`/atelier/produits-finis/emplacement`)

1. Saisie ou scan de l'emplacement ; à 9 caractères, recherche aussitôt. Moins de 9 : **tous les emplacements qui commencent
   ainsi** (`LIKE 'saisie%'` du PHP ; `%` et `_` saisis sont pris tels quels).
2. Les unités en stock (quantité > 0), triées par emplacement, article, SSCC : SSCC, article, désignation, quantité, OF, client,
   dépôt, emplacement, groupage (palette en jaune), conditionnement final ; une unité touchée ouvre sa fiche.

Au plus 500 unités (avertissement « précisez l'emplacement ») : une saisie d'un caractère ramènerait tout le stock.
Rien : « Emplacement vide ou non trouvé. »

## 3. Réédition de l'étiquette (bouton « Réimprimer l'étiquette » de la fiche d'une unité)

Appel de **DOS158NAV** (bibliothèque des programmes `Db2:BibliothequePgm`, NP11P en dur dans le PHP) par `QSYS2.QCMDEXC`,
paramètre : société sur 4, SSCC sur 18, profil d'impression sur 10. Profil : paramètre `ATELIER / PROFILIMPR` de l'opérateur
(PAUSER = login) sinon de la société (script `db/db2/20261207-1400_SAASPARDEF_atelier_impression.sql`) ; il remplace le
paramètre « operateur » de chaque terminal. Vide : profil à blanc, comme un terminal non paramétré. Contrôles ajoutés : droit
de consultation, unité existante dans la société. Échec de l'appel : message et journal.

## 4. Écarts au PHP

- Statut « en stock » identique partout (hors 0, 5, 6, 7) : le PHP montrait, dans les unités d'une référence, des unités sorties
  (6) ou retournées (7) et celles d'un autre indice.
- Requêtes paramétrées, société de la session, droit contrôlé par le serveur.
- Jointures externes pour la consultation d'un emplacement (une unité sans OF ni client restait invisible dans le PHP) ; BL
  de l'unité (`NUMERO_BL`) comme la fiche, et non celui du colisage.

## 5. Fichiers

- Partage : `IAtelier.StockReferenceAsync`, `ContenuEmplacementAsync`, `ReediterEtiquetteAsync` ; `StockReference`,
  `StockEmplacement`, `UniteStock`, `ContenuEmplacement`, `ReeditionEtiquette` ; adresses et fonctions 14 / 15 livrées.
- Serveur : `Donnees/AtelierDb2.Consultations.cs` ; colonnes et jointures d'une unité mises en commun (`ColonnesUnite`,
  `JointuresUnite`, `LireUnite` dans `AtelierDb2.cs`) ; `ParametreAsync` lit aussi la valeur de l'opérateur ;
  `Services/ReglesConsultation.cs` ; API `GET /reference?article=`, `GET /emplacement?code=`, `POST /etiquette`.
- Client : `PageConsultationReference`, `PageConsultationEmplacement` ; `PageInformationsUnite` (ouverture par `?sscc=`,
  bouton de réédition).
- Tests : `ReglesConsultationTests` ; `ReglesAtelier` (adresses T2).

## 6. À vérifier en recette

- Valeurs `DEPOTSURPLUS` et `TYPESTOCKPF` de la société ; profil `PROFILIMPR` des opérateurs ou de la société.
- Réédition : l'étiquette sort sur l'imprimante attendue (DOS158NAV).
- Retour arrière depuis une fiche ouverte par une consultation : la consultation est à relancer (pas de mémoire de l'écran).
