# Offre de prix : intégration au module Devis (analyse, 13/11/2026)

*Sans code. Sources : projet WinDev `C:\Mes Projets\Offre` (FEN_Offre et 10 fenêtres, modifié le 08/07/2026) et les
fiches de rétro-doc `Outils\retrodoc-saas\module-devis-ventes\fiches\Offre.md`, `Envoioffres.md`, `fiches\MAJOFFRE.md`,
`glossaire-lotDV-A.md` (analyse du 29/10, réponses de David).*

## 1. Ce que fait Offre.exe

La **lettre d'offre de prix** qui accompagne un devis : une par devis + version + **langue** (table `OFFRE`), valable
pour toutes les hypothèses (quantités). Document **RTF en 4 chapitres** : entête, corps, prix, pied.

| Étape | Aujourd'hui |
|---|---|
| Création | depuis les **canevas** (`CANOFFRE` : type de produit, catégorie, sous-catégorie, chapitre, langue ; corps en brochure ou liasse, prix horizontal ou vertical ; repli sous-catégorie → catégorie → type à blanc), ou par **copie** de l'offre d'un autre devis (corps seul ou globalité) |
| Remplissage | **125 mots-clés** `<$XXXX>` (devis, client, représentant, fabricant, formats, textes techniques, conditions de règlement, livraison, prix, frais…) et 3 blocs répétés : `<DETAIL>` (éléments), `<DETAILPRIX>` (hypothèses), `<DETAILFRAIS>` (frais annexes) |
| Retouche | texte libre dans un contrôle RTF, textes types personnels (fichiers du poste) ou communs (`OFRTXT`), sauts de page, retraits, rechargement d'un chapitre |
| Prix | FEN_Prix : PV, unité, PV mini / conseillé, date de prix par hypothèse, frais annexes (D5000F, D50005) |
| Sortie | aperçu, impression avec ou sans logo (par enseigne), PDF, e-mail Outlook (contact du devis + PJ société AA000Y.PGPDFO) |
| Envoi groupé | Envoioffres : offres d'un tiers sur une période, PDF régénérés par `Offre.exe … I`, un e-mail Outlook (contacts PRT051F `CNOFFRE` / `CNOFFRED`) |
| Paramétrage | FEN_Canevas (canevas par chapitre et langue), FEN_TexteType, marges, valeurs par défaut |

Anomalies relevées (fiche Offre) : verrou PRTLCK sans expiration, lecture sans filtre de langue, FEN_Prix sans filtre
`RCOUT`, `INSERT` positionnel dans D50005, SQL concaténé, fichiers temporaires partagés (IFS `/home/Temp/TexteType.rtf`,
répertoire de l'exe), pas de transaction prix + frais.

## 2. Ce que le prototype a déjà

- **Liste des devis** : badge « Offre » (comptage `OFFRE`), menu contextuel avec « 📄 Saisie de l'offre » et
  « 👁 Aperçu de l'offre » grisés (« Prochaine étape »).
- **Saisie du devis** : PV remis, unité, date de prix par hypothèse, PV mini / conseillé, frais annexes avec recherche
  SPF010 (lots S3b, S5e) : **FEN_Prix est déjà couvert**, avec le filtre `RCOUT` correct et une transaction.
- **Clients** : contacts avec leurs rôles de destinataire, dont « Offre » (`CNOFFRE` / `CNOFFRED`).
- **Messagerie (Noyau)** : SMTP de la société, brouillon .eml, garde-fou `Messagerie:Mode`, journal ENV100 (ARC, BL,
  factures) : un type « OFR » suffit.
- **Éditions PDF (QuestPDF)** : ARC, BL, factures, récapitulatif du devis, logo et en-tête société.
- **Moteur de devis** : toutes les données des mots-clés (formats, format ouvert par type de pli, couleurs, prix…).

## 3. Où l'offre se branche

```mermaid
flowchart LR
    L[Liste des devis] -->|menu : Offre| O
    F[Fiche devis] -->|onglet / bouton Offre| O
    S[Saisie du devis] -->|prix, unité, frais annexes| F
    O[Offre d'une version<br/>/ventes/devis/n/v/offre] -->|Générer| G[Canevas + mots-clés]
    O -->|Copier| C[Offre d'un autre devis]
    O -->|PDF| P[Document QuestPDF]
    O -->|Envoyer| E[Messagerie + ENV100 « OFR »]
    LO[Liste des offres d'un client<br/>ex-Envoioffres] --> E
    PC[Paramétrage : canevas, textes types] --> G
```

- L'offre est une **page de la version du devis** (`/ventes/devis/{n}/{v}/offre?langue=`), ouverte depuis la liste et
  la fiche ; « Modifier les prix » renvoie à la saisie du devis (FEN_Prix n'est pas recopiée).
- Envoioffres devient une **action d'envoi** (liste des offres d'un client ou prospect sur une période, cases à cocher,
  un message), sur le modèle de l'envoi des factures.
- Le paramétrage (canevas, textes types communs) va dans un écran de paramétrage du module Ventes.

## 4. La vraie décision : le format du texte

Tout Offre.exe repose sur le RTF : stockage (CLOB RTF dans `OFFRE`, `CANOFFRE`, `OFRTXT`), génération (recherche et
remplacement de balises dans le contrôle RichEdit, blocs répétés par copier-coller RTF, colonnes du prix par
tabulations) et impression (état WinDev). Un navigateur ne sait ni éditer ni imprimer du RTF.

| | A. Garder le RTF (cohabitation) | B. Nouveau format (offre structurée) |
|---|---|---|
| Principe | `OFFRE` / `CANOFFRE` restent la référence ; RTF converti en HTML pour l'affichage et l'édition, reconverti en RTF à l'enregistrement | modèles et offres en blocs (paragraphes, tableau des prix, listes) avec mise en forme simple ; nouvelles tables ; anciennes offres et canevas importés une fois |
| Offre.exe, Envoioffres, ConsultationDevis WinDev | continuent de voir et d'imprimer les offres faites dans le SaaS | ne voient pas les offres faites dans le SaaS : bascule **par société** |
| Mise en forme | limitée à ce que la conversion aller-retour garde (gras, italique, souligné, taille, alignement, retraits, tabulations) ; risque de dégrader des offres complexes | maîtrisée de bout en bout ; tableau des prix et détail des éléments en vrais tableaux |
| PDF | rendu du HTML converti vers QuestPDF (sous-ensemble) | QuestPDF direct, comme l'ARC et les factures |
| Effort | conversion RTF ↔ HTML (bibliothèque RtfPipe pour la lecture, écriture RTF maison), cas limites | moteur de modèle + import des canevas existants (RTF → blocs), plus simple ensuite |
| Fin de vie | il faudra quand même passer à B à la fin de la cohabitation | définitif |

Le moteur de génération (canevas, repli, 125 mots-clés, blocs répétés, présentations brochure / liasse et prix
horizontal / vertical, logo par enseigne, langue du client) est le même dans les deux cas : seul le format du texte
change.

## 4 bis. Décision de Julien (13/11) : nouveau format **DOCX**, avec un script de conversion

Langues : français (` `) et anglais (`1`), comme aujourd'hui.

Conséquences :
- **Modèles (canevas)** : un fichier .docx par chapitre (entête, corps, prix, pied), par type de produit / catégorie /
  sous-catégorie / langue et présentation, avec les mêmes mots-clés `<$XXXX>` et les mêmes blocs répétés. Le repli
  sous-catégorie → catégorie → type à blanc est gardé.
- **Génération** : assemblage des 4 chapitres en un seul .docx, remplacement des mots-clés et duplication des blocs
  avec le SDK Open XML (déjà présent dans la solution par ClosedXML). Piège connu : Word coupe parfois un mot-clé en
  plusieurs « runs » ; les paragraphes sont normalisés avant le remplacement. Les blocs `<DETAILPRIX>` deviennent des
  lignes de tableau Word plutôt que des tabulations.
- **Script de conversion** (une fois par société, à la bascule) : CANOFFRE, OFRTXT et OFFRE (RTF) → .docx. Word sur un
  poste Windows (PowerShell, fidélité maximale) ou LibreOffice sans interface (`soffice --convert-to docx`, utilisable
  sur un serveur). Contrôle après conversion : mots-clés intacts, nombre de canevas et d'offres.
- **Édition** : le .docx s'édite dans Word, pas dans le navigateur (voir questions).
- **PDF** : QuestPDF ne lit pas le .docx ; il faut un convertisseur DOCX → PDF côté serveur (LibreOffice sans interface,
  gratuit, ou une bibliothèque .NET payante).
- **Stockage** : nouvelles tables (offre, modèles, textes types) avec le fichier .docx ; Offre.exe ne voit plus les
  offres faites dans le SaaS, d'où une bascule par société.

### Choix complémentaires de Julien (13/11)

| Sujet | Choix |
|---|---|
| Édition | **Dans Word, télécharger / déposer** : « Modifier dans Word » télécharge le .docx ; le dépôt de la version retouchée est refusé si l'offre a changé entre-temps (empreinte), ce qui remplace le verrou PRTLCK |
| PDF | **LibreOffice sans interface** sur le serveur (poste de développement, VM de recette, puis SaaS) |
| Stockage | **Nouvelles tables DB2** dans la bibliothèque des données (NP11F), à créer par script SQL : offre (société, devis, version, langue, fichier .docx, empreinte, dates, profil), modèles (type de produit, catégorie, sous-catégorie, chapitre, langue, présentation, fichier), textes types communs |

**Principe (Julien, 13/11) : coller au plus près du fonctionnement standard d'Offre.exe.** Les textes types personnels
sont récupérés. Ils ne sont pas rangés par utilisateur : Offre.exe les lit dans `<répertoire de Offre.exe>\TexteType\Offre\*.rtf`
(`fRepExe()`), donc ils sont propres à **une installation** d'Offre.exe (un poste si l'exe est local, tous les
utilisateurs d'un partage si l'exe est sur le réseau). La conversion les rattache à cette installation.
Offre.exe est installé **sur chaque poste** (Julien, 13/11) : chaque dossier ramassé est converti en textes
personnels (OFR220.OTPROF) du profil de l'utilisateur habituel du poste, indiqué à la conversion.

## 5. Découpage proposé

| Lot | Contenu | Remplace |
|---|---|---|
| O0 | **Script de conversion** RTF → DOCX (canevas, textes types communs, offres) et tables cibles | MAJOFFRE (obsolète) |
| O1 | **Aperçu PDF d'une offre** (DOCX → PDF, langue choisie, logo par enseigne) ; menu « Aperçu de l'offre » actif | aperçu de ConsultationDevis, `Offre.exe … V` |
| O2 | **Moteur de génération** : canevas avec repli, mots-clés, blocs répétés, présentations ; tests sur des offres réelles (comparaison au texte généré par Offre.exe) | DecodeOffre, Chargement*, Presentation* |
| O3 | **Saisie de l'offre** : création (canevas ou copie corps / globalité), langue, éditeur par chapitre, rechargement d'un chapitre, textes types communs, enregistrement, verrou avec expiration ou contrôle optimiste | FEN_Offre, FEN_CopierOffre, FEN_TexteType |
| O4 | **Envoi** : unitaire depuis l'offre et groupé par tiers (contacts `CNOFFRE` / `CNOFFRED`, PJ société PGPDFO, journal ENV100 « OFR ») | ApercuNew (e-mail), Envoioffres |
| O5 | **Paramétrage** : canevas par chapitre / langue / présentation avec aperçu, textes types communs | FEN_Canevas, FEN_Apercu, FEN_TexteType (communs) |

O1 donne vite un résultat visible (les offres existantes s'affichent dans le prototype). O2 est le cœur et conditionne
O3 à O5.

## 6. Questions

1. **Format** : A (RTF, cohabitation avec Offre.exe) ou B (nouveau format, bascule par société) ?
2. **Langues** : seulement ` ` français et `1` anglais ?
3. **Textes types personnels** (fichiers RTF sur chaque poste) : les reprendre en base par utilisateur, ou ne garder que
   les communs ?
4. **Envoioffres** : exclure les devis passés en commande ? Joindre la PJ société (CGV ?) à l'envoi groupé ?
5. Points ouverts de la fiche : AA0001 ou AA0001F pour le format ouvert (brochure / liasse) ; DEFATL `T`/`2` et `L`/`1`.

## 7. Lot O0 : conversion (13/11, société 8 PRINTOR)

Outil `src/NetPrint.ConversionOffres` (Word par COM, README dans le projet). Résultat sur la base de test :
**18 modèles** (CANOFFRE → OFR210), **8 offres** (OFFRE → OFR200, 4 chapitres repérés par les signets
`Chapitre_Entete / Corps / Prix / Pied`), **12 textes types communs** (OFRTXT → OFR220), 0 erreur.

- Tables à **journaliser** (STRJRNPF) avant la conversion : sinon SQL7008 (écriture sous transaction refusée).
- Db2 for i refuse les paramètres « ? » dans la liste d'un SELECT (SQL0418) : insertion par `INSERT … VALUES` après
  contrôle d'existence.
- Constats pour O2, sur les 18 modèles : 172 balises (`<$…>`, `<DETAIL>`…) dont **4 coupées** par Word en plusieurs
  morceaux de texte (toutes `<\DETAILPRIX>`) : la génération doit recoller les morceaux d'un paragraphe avant le
  remplacement. Pas de tableau ni d'image : la présentation « horizontale » des prix est faite de tabulations, à garder
  telle quelle (fonctionnement standard).
- Reste : textes types personnels des postes (`--dossier=… --profil=…`).

## 8. Lot O1 : aperçu PDF (13/11)

- `GET /api/ventes/devis/{n}/{v}/offre?langue=fr|en&logo=true|false` ; menu de la liste « 👁 Aperçu de l'offre (PDF) »
  et « … sans logo », bouton « 👁 Offre » de la fiche. Langue absente : la première disponible, français d'abord.
- `IOffresDevis` (Contrats), `OffresDb2`, `OffresDevisService` + règles `OffresDocx` (testées sans base ni Word).
- **Logo = fond de page entier** (ETAT_Offre..ImageFond : papier à en-tête), pas un petit logo : image ajoutée derrière
  le texte, à la taille de la page, dans l'en-tête de chaque section (copie du .docx, l'offre enregistrée ne change pas).
  Fichier cherché comme Offre.exe (R14) dans le dossier des logos de l'application (Documents:Logos, sinon `Logos` de
  NetPrint.Web) : LogoOfr, LogoOfr<soc 4 chiffres><enseigne>, Logo<soc><enseigne> (ou sans enseigne LogoOfr<soc>,
  Logo<soc>), en .jpg puis .bmp ; enseigne = D5000F.DEOPT4 de l'hypothèse 1. À copier depuis le dossier d'Offre.exe.
- Repères « ------------ saut de page ------------- » retirés à l'impression (ApercuOffre). Nom du PDF :
  « <mot directeur> Offre <devis>-<version>.pdf » (R15).
- **Conversion PDF** : `IConvertisseurPdf` (Socle) ; `Documents:ConvertisseurPdf` = **Word** (appsettings.Development,
  poste de développement) ou **LibreOffice** (défaut, serveur : `Documents:LibreOffice` = chemin de soffice). Une
  conversion à la fois.
- Paquet ajouté : DocumentFormat.OpenXml 3.3.0.
- Non repris dans O1 : marges et retrait à gauche d'Offre.ini (propres à chaque poste) : la page est celle du .docx.
- **Marges d'impression (recette du 20/11)** : Offre.exe appliquait avant l'impression (`iMarge`) les marges
  `[GENERAL] Haut / Bas / Gauche / Droite` d'Offre.ini (menu « Marges », en mm). Sans elles, le texte des pages 2 et
  suivantes démarrait sur le papier à en-tête. Repris comme dans Offre.exe, par une fenêtre **« 📐 Marges
  (millimètres) »** (Gauche, Droite, Haut, Bas ; Valider / Annuler), ouverte par **⚙ Paramètres > Marges d'impression
  des offres** de l'écran Devis. Les marges ne sont plus propres au poste mais à la **société** : paramètres
  `SAASPARDEF` / `SAASPARVAL`, domaine `OFFRE`, clés `MARGEGAUCHE`, `MARGEDROITE`, `MARGEHAUT`, `MARGEBAS`
  (script `db/db2/20261120-1500_SAASPARDEF_marges_offre.sql`, défaut 0 ; valeur en mm, point décimal ; écriture par
  `IParametresSaas.EcrireAsync`, PAUSER à blanc, PADMOD / PAUMOD tenus). Contrôle : de 0 à 100 mm. Elles sont
  appliquées à toutes les sections du .docx à l'aperçu et à l'impression (PDF), avec ou sans fond de page ; une marge
  à 0 garde celle du .docx ; le .docx enregistré n'est pas modifié. Le retrait à gauche (`RetraitGauche`) n'est pas
  repris.
- **Validé par Julien le 13/11** : aperçu du 95875/0 identique à Offre.exe (poste, Word). **Validé sur la VM de recette
  le 16/11** (LibreOffice), après deux corrections :
  - LibreOffice est cherché dans `Program Files\LibreOffice\program\soffice.exe` quand `Documents:LibreOffice` est vide ;
  - le pilote IBM i Access de la VM lève `OverflowException` (OdbcDataReader.GetSqlType, longueur SQLLEN hors des
    32 bits) sur **toute colonne binaire**, BLOB comme VARBINARY : les fichiers .docx sont lus par morceaux en
    hexadécimal (`HEX(CAST(SUBSTR(col, pos, 16000) AS VARBINARY(16000)))`, `OffresDb2.LireFichierAsync`).
  - Les routes d'offre affichent toute erreur en clair, avec le début de la pile (`VentesModule.ErreurOffre`).

## 9. Lot O2 : génération depuis les modèles (16/11, compilé / testé : à faire par Julien)

Décisions de Julien (16/11) : générer + aperçu **sans rien écrire dans OFR200** (l'enregistrement vient avec la saisie,
O3) ; unité « le tout » : prix total = PV ; coefficients de pli comme Offre.exe (AA0001F en liasse, AA0001 en brochure).

- `GET /api/ventes/devis/{n}/{v}/offre/generee?langue=fr|en&logo=true|false&format=pdf|docx` ; menu de la liste
  « ⚙ Offre générée depuis les modèles (PDF) » et « … (Word) ». Langue absente : celle du client (AA0003.CDOP10).
- `Donnees/OffresDb2.Generation.cs` : les requêtes d'Offre.exe, paramétrées (en-tête, client / prospect / adresse,
  civilité, textes techniques, éléments, couleurs, libellés OFR020F, plis, prix, frais, modèles OFR210 avec repli).
- `Services/OffreRegles.cs` : valeurs des mots-clés (DecodeEntete, PresentationLiasse / Brochure, DecodePrix, DecodeFrais).
- `Services/OffreGeneration.cs` : assemblage des 4 chapitres (signets `Chapitre_…`), balises recollées, blocs
  `<DETAIL>`, `<DETAILPRIX>` (horizontal : une ligne par hypothèse ; vertical : une colonne), `<DETAILFRAIS>`,
  `<US>…<\US>`, mots-clés. Tests `OffreGenerationTests` (27 cas, sans base ni Word).

Écarts voulus par rapport à Offre.exe :

| Sujet | Offre.exe | Prototype |
|---|---|---|
| Devis à plusieurs types de coût | aucune sélection (lignes C et T mélangées, éléments en double en liasse) | un seul type de coût, C d'abord ; hypothèse 1 d'abord pour l'en-tête |
| Prix total, unité « le tout » (TNUM = 999999999) | divisé par TNUM sauf code `LT` | non divisé (comme `LT`), pour `<$EPXQ>`, `<$EPMU>`, `<$EB1U>` |
| `<$ELUS>` (libellé du prix à l'unité suivante) | « Le Mille » si TNUM = 999999999 | **gardé** : c'est le libellé du mille en plus, pas de l'unité de vente |
| Civilité `<$CCIV>` | vide quand le contact du devis est trouvé tel quel (variables non associées) | rendue dans les deux cas |
| `<$DOUG>` | calculé mais jamais remplacé | remplacé |
| Couleurs `<$DLCR>` / `<$DLCV>` | décalage d'un élément quand un élément n'a pas de ligne D60003 ; espaces en trop en brochure | une valeur par élément, libellés séparés par un espace |
| Format ouvert en brochure | lu sur la ligne suivant le groupe | lu sur la première ligne du groupe |
| Mot-clé de prix hors du bloc | 1re occurrence = 1re hypothèse, les autres = devis | valeur du devis, à défaut de la 1re hypothèse |
| Valeur sur plusieurs lignes (`<$CHFA>`, `<$ENOR>`) | nouveaux paragraphes | retours à la ligne dans le même paragraphe |
| Présentation verticale | une ligne sans mot-clé est recopiée | elle est laissée telle quelle |

À contrôler par Julien : comparer sur 3 devis de la société 8 l'offre générée et celle d'Offre.exe (« Réinitialiser »).
Non couvert : présentation verticale non essayée sur un vrai modèle (les 18 modèles de la société 8 sont en H).

## 10. Lot O3a : première version de la saisie (16/11) — remplacée, voir le § 11

Première livraison : page par langue, création, copie « corps ou globalité », régénération, puis (O3b) un éditeur de
texte ligne par ligne et (O3c) la mise en forme par ligne. **Tout cela est supprimé** après l'essai de Julien : la
retouche reste dans Word. Ce qui en est gardé : `CreerAsync`, `OffresDb2.EnregistrerAsync` (OFR200 : INSERT, ou UPDATE
qui garde la création ; empreinte SHA-256 ; origine G générée, P copiée, D déposée) et `OffreGeneration.RemplacerChapitre`
(copie du corps, repéré par le signet `Chapitre_Corps` posé par la conversion O0 comme par la génération).

## 11. Lot O3 (suite) : le document s'ouvre dans Word, le client le redépose (16/11)

Décision de Julien et David (16/11), après l'essai de la retouche dans la page : **on en reste au .docx et à Word**.
L'éditeur de texte dans la page et la mise en forme ligne par ligne (O3b / O3c) sont **supprimés** : l'utilisateur final
est le client, et il faisait ses retouches directement dans le document ; on garde ce geste.

Le menu de la liste des devis n'a plus « Saisie de l'offre » mais une entrée dont le libellé suit l'état du devis :

| Entrée | Quand | Ce qui se passe |
|---|---|---|
| **Créer l'offre** | le devis n'a pas d'offre | **une seule question** : copier l'offre d'un autre devis (son numéro et sa version), ou « Créer sans copier ». L'offre est enregistrée aussitôt et on revient à la liste : le menu du devis propose alors « Modifier l'offre » |
| **Modifier l'offre** | le devis a déjà une offre | son .docx s'ouvre dans Word (adresse `…/offre?ouvrir=true`), et la page attend le document retouché dans la zone de dépôt. « Annuler » revient à la liste sans rien changer |

Le badge « Offre » de la liste des devis ne comptait que la table `OFFRE` (celle d'Offre.exe) : les offres faites dans
l'application étaient invisibles, et le menu proposait « Créer l'offre » sur un devis qui en avait déjà une. Le comptage
porte maintenant sur **`OFFRE` et `OFR200`** (une offre convertie est dans les deux, seul « plus de zéro » compte) —
donc `OFR200` doit exister dans la bibliothèque, ce que fait le script `db/db2/20261113-1500_OFR_offres_docx.sql`.
La page de l'offre remet aussi d'équerre la ligne du devis dans la liste gardée en session.

Le téléchargement n'est déclenché que par « Modifier l'offre » (le drapeau `ouvrir` de l'adresse) : arriver sur la page
autrement n'envoie jamais de fichier. Après une création, la ligne du devis est marquée dans la liste gardée en session
(`EtatConsultationDevis.Lignes`), pour que son menu propose aussitôt « Modifier l'offre » sans relancer la recherche.

- La langue est celle du client (AA0003.CDOP10), sans choix à faire.
- La copie reprend **le corps seul** (l'entête, le prix et le pied viennent des modèles et des valeurs de ce devis-ci) :
  Offre.exe demandait « corps ou globalité », ce choix est retiré pour ne poser qu'une question.
- **L'offre est enregistrée dès sa création** (origine `G` créée, `P` copiée) : le devis porte aussitôt le badge
  « Offre », l'aperçu PDF marche, et le dépôt a une empreinte à comparer.
- Le .docx est **fabriqué en arrière-plan** (en mémoire, sur le serveur) puis rangé dans OFR200.OFFICH : à la création,
  **rien n'apparaît chez le client** — aucun téléchargement, aucun fichier, aucune fenêtre. Le document n'arrive sur son
  poste que lorsqu'il choisit « Modifier l'offre ».
- **Dépôt** : glisser-déposer du .docx n'importe où sur la carte de dépôt (ou clic pour choisir le fichier). Contrôles : fichier au format .docx
  (en-tête zip), 16 Mo au plus (taille de la colonne OFR200.OFFICH), et **empreinte** : si l'offre a changé depuis son
  ouverture, le dépôt est refusé (« rouvrez le fichier avant de le déposer »). Origine `D` après dépôt.
- **Écran de modification** : le document part dans Word, la page attend son retour, « Annuler » revient à la liste.
  Après le dépôt, retour à la liste. Depuis le 19/11, une carte « Reprendre depuis les modèles » sous la zone de dépôt
  (voir § 12, point 4) propose « Recharger le chapitre » et « Refaire toute l'offre » (le « Réinitialiser »
  d'Offre.exe).
- `GET /api/ventes/devis/{n}/{v}/offre/fichier` sert le .docx enregistré ; l'aperçu PDF reste sur `…/offre`.
- **Menu du devis, après les essais sur la VM (17/11)** : les deux entrées « Offre générée depuis les modèles »
  (PDF et Word) sont retirées — elles faisaient doublon avec « Créer l'offre » ; la route `…/offre/generee` reste
  pour comparer à Offre.exe. « Aperçu de l'offre » est **grisé tant que le devis n'a pas d'offre**, et, sans langue
  demandée, l'aperçu prend maintenant **la langue du client** (anglais pour DIOR) au lieu du français d'abord.
- `IOffresDevis` : `LireSaisieAsync` (l'offre de la langue du client et son empreinte), `CreerAsync`, `FichierAsync`,
  `DeposerAsync`, `RechargerChapitreAsync`. Supprimés : lecture et écriture du texte, textes types (OFR220 reste pour O5).

**Essayé et validé par Julien le 17/11** (poste, société 8) : création depuis les modèles, copie d'un autre devis,
ouverture dans Word, retouche, dépôt, enregistrement en base. L'écriture du .docx dans OFR200 passe donc bien par le
pilote IBM i Access (paramètre binaire), ce qui restait le point incertain. **Pas encore essayé sur la VM de recette.**

Corrections faites pendant les essais : adresse `?ouvrir=true` (Blazor refusait `1` et cassait l'écran) ; téléchargement
par lien au lieu de `window.open(…, "_self")`, qui annulait l'appel JavaScript en quittant la page ; `preventDefault`
retiré de la zone de dépôt, qui empêchait le navigateur de remettre le fichier déposé dans le champ.

Non fait : ouvrir le document **depuis** Word et l'y réenregistrer sans dépôt (protocole `ms-word:` + WebDAV). C'est la
seule façon d'éviter le geste du dépôt ; à reprendre si le dépôt gêne le client. Rien n'est à installer sur les postes.

## 12. Ce qu'il reste à faire

| | Sujet | Détail |
|---|---|---|
| 1 | **Essais sur la VM de recette** | O3 et O4 : créer, modifier, déposer, aperçu PDF (LibreOffice), envoi unitaire et groupé. Un essai global de création d'offre était en cours le 17/11 |
| 2 | **Compiler le lot O5** | rien de O5 n'est passé par `dotnet build` / `dotnet test` ; tout est non commité sur la branche `ventes/offre-o5` |
| 3 | **Essayer le lot O5 sur le poste** | la page `/ventes/offres/modeles` (menu « ⚙ Paramètres » de l'écran Devis) : aperçu, dépôt, copie entre langues, suppression, textes types |
| 4 | ~~**« Recharger un chapitre » et « refaire toute l'offre »**~~ | Fait le 19/11 (branche `ventes/offre-recharger-chapitre`) : `PageOffreDevis.razor`, carte « Reprendre depuis les modèles » sous la zone de dépôt : liste Chapitre (Entête, Corps, Prix, Pied ; Prix par défaut), « ↻ Recharger le chapitre » (`RechargerChapitreAsync` : seul ce chapitre est refait depuis les modèles et les valeurs actuelles du devis) et « ↻ Refaire toute l'offre » (`CreerAsync` avec remplacement : retouches perdues). Confirmation, enregistrement aussitôt, relecture puis réouverture dans Word (l'exemplaire déjà ouvert est périmé : son dépôt serait refusé par l'empreinte) |
| 5 | **Bascule d'une société** | lancer `NetPrint.ConversionOffres` sur les autres sociétés, décider quand Offre.exe est retiré, et prévoir le cas d'une bibliothèque sans OFR200 (la liste des devis en dépend maintenant) |
| 6 | **Suppression d'une offre** | absente d'Offre.exe, pas faite ; à décider |
| 7 | **Points en suspens** | `<$ELUS>` laissé à « Le Mille » pour une unité « le tout » ; présentation verticale des prix jamais essayée (les 18 modèles de la société 8 sont en horizontal) ; marges d'Offre.ini reprises le 20/11 (paramètres de la société, domaine `OFFRE`), retrait à gauche non repris |
| 8 | **Hors offre** | le test `ComptabilisationSageBaseTests.Fichier_des_factures_de_la_societe_55` échoue (lecture réelle NP11F) ; `AttenduStockTests` : 2 écarts de 100 sur les références 032215 et 032239 |

## 13. Lot O4 : envoi des offres par e-mail (17/11, compilé, essayé, fusionné)

Décisions de Julien (17/11) : envoi **unitaire et groupé** dans la même livraison ; même mécanique que les factures et
les BL (brouillon Outlook ou envoi direct par le serveur de la société, journal ENV100) ; **devis passés en commande
exclus** de l'envoi groupé. **Le message ne porte que les offres** : pas de pièce jointe de société (Julien, 17/11 —
Offre.exe joignait AA000Y.PGPDFO, un fichier du poste, invisible depuis le serveur).

- Menu de la liste des devis : « ✉ Envoyer l'offre… » (grisé sans offre) ouvre la fenêtre d'envoi ;
  « ✉ Envoyer les offres du tiers… » ouvre la page d'envoi groupé sur le client ou le prospect du devis.
- Page `/ventes/offres/envoi` (`PageEnvoiOffres.razor`) : client ou prospect, période de **date de devis**, liste des
  offres cochables (devis, date, langue, désignation, aperçu), puis la même fenêtre d'envoi.
- `IEnvoiOffres` (Contrats) : `OptionsAsync`, `PreparerMessageAsync`, `EnvoyerAsync`, `PdfEnvoyeAsync`,
  `RechercherAsync`, `TiersDuDevisAsync` ; `EnvoiOffresService`, `EnvoiOffresDb2`,
  `FenetreEnvoiOffre.razor`. Route `GET …/offre/envois/{id}/pdf` (PDF tel qu'il est parti).
- **Destinataires** : contacts du tiers habilités aux offres (PRT051F.CNOFFRE), cochés d'office s'ils sont
  destinataires par défaut (CNOFFRED) ; sans contact par défaut, tous sont proposés. Le premier choisi est le
  destinataire, les autres passent en copie.
- **PDF** : produit à la demande par l'aperçu du lot O1 (fond de page, langue du client), un par offre.
- **Objet** : « Offre de prix 15452/0 » pour une offre ; « <nom réduit société> - Offres de prix <tiers> » pour un
  groupe, comme Envoioffres.
- **Journal ENV100** : type « OFR », RDOSS = n° de devis, ENDCLE = version, une ligne par offre avec son PDF, toutes
  sous le même identifiant de message. Le journal ne fait jamais échouer un envoi déjà parti.
- 50 offres au plus par message.

Écarts voulus par rapport à Envoioffres :

| Sujet | Envoioffres | Prototype |
|---|---|---|
| Devis passés en commande | filtre `detag = ' '` resté en commentaire | exclus de la recherche |
| Destinataire | vide si la 1re adresse n'est pas cochée (anomalie 1) | le premier choisi, les autres en copie |
| Contacts supprimés | pas filtrés au comptage (anomalie 2) | `CNTAG <> '*'` partout (lecture du Noyau) |
| PDF | tous régénérés à l'ouverture, en bloquant (anomalie 6) | produits seulement pour les offres cochées, à l'envoi |
| Pièce jointe société | lue mais pas jointe (anomalie 5) | abandonnée : seules les offres partent |
| Doublons client | possibles (groupement par date de devis, anomalie 4) | `SELECT DISTINCT` par devis et version |

Non fait : l'historique des envois n'est pas montré dans la liste des devis (il l'est dans la fenêtre d'envoi) ;
pas de relance automatique ni de suivi d'ouverture.

## 14. Lot O5 : paramétrage des modèles et des textes types (17/11, écrit, **pas encore compilé**)

Décisions de Julien (17/11) : écran **dans les Paramètres** (c'est un paramétrage, pas le parcours du commercial) ;
textes types **repris** ; sur les modèles, **retouche, création, suppression et copie entre langues**, comme FEN_Canevas.

- Page `/ventes/offres/modeles` (`PageModelesOffre.razor`), atteinte depuis l'écran Devis : le bouton
  « ⚙ Valeurs par défaut » devient **« ⚙ Paramètres »** et ouvre un menu déroulant à deux entrées — « ⚙ Valeurs par
  défaut » (la fenêtre d'avant, inchangée) et « 📄 Modèles d'offre de prix » (la page) — sur le patron du bouton
  « ▦ Colonnes » du même écran (Julien, 17/11 : la page Paramètres du menu utilisateur est peu visible, et une
  rubrique « Paramétrage » dans la fenêtre faisait doublon avec le mot « Paramètres » du bouton).
  La page a deux parties : les modèles (OFR210), les textes types (OFR220).
- **Modèles** : la liste montre chapitre, type de produit, catégorie, sous-catégorie, langue, présentation, date et
  taille. Par modèle : aperçu PDF (le document tel quel, balises comprises, comme FEN_Apercu), téléchargement du
  .docx, dépôt du document retouché, copie vers l'autre langue (après confirmation, remplace celui qui s'y trouve),
  suppression (après confirmation ; les offres déjà créées ne changent pas).
- **Création** : chapitre, langue, type de produit, catégorie, sous-catégorie, présentation si c'est le corps
  (brochure / liasse) ou le prix (horizontale / verticale), puis le .docx déposé. Parties laissées vides = modèle
  valable partout, c'est le repli de la génération.
- **Textes types** : liste des communs et de ceux du profil connecté, avec téléchargement, remplacement du document,
  changement de désignation ou de portée (commun / personnel) et suppression. Un texte personnel n'est lisible que
  par son profil.
- `IParametrageOffres` (Contrats), `ParametrageOffresService`, `ParametrageOffresDb2`. Routes :
  `GET …/offres/modeles/{type}/{cat}/{scat}/{chapitre}/{langue}/fichier?format=docx|pdf` (« _ » pour une partie à
  blanc) et `GET …/offres/textes-types/{id}/fichier`.
- Contrôles : chapitre E / C / P / I, langue fr / en, sous-catégorie seulement avec sa catégorie, présentation
  cohérente avec le chapitre, fichier .docx (en-tête zip) de 16 Mo au plus. Tests `ParametrageOffresTests`.
- `OffresDb2.LireFichierAsync` devient `internal` : les modèles et les textes types se lisent par le même chemin
  (hexadécimal par morceaux), seul qui marche avec le pilote de la VM.

Non fait : l'arbre par chapitre de FEN_Canevas (une simple liste triée suffit à 18 modèles) ; les listes de choix des
types de produit, catégories et sous-catégories (saisie libre, contrôlée sur la longueur) ; l'essai d'un modèle sur un
devis réel (la route `…/offre/generee` le fait déjà pour l'offre entière).
