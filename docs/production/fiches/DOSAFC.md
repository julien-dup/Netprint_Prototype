# DOSAFC — Historique de composition d'un dossier de fabrication (box, format, fers à dorer, gaufrages, BAT découpe)

> *Source :* `DOSAFC.rpgle` (1 641 l.), DSPF `DOSAFCFM` (337 l.) — *Type :* RPGLE (SQL embarqué), `bnddir('AXISRV')`
> *Date d'analyse :* 2026-11-13 — *Module :* ordres / dossiers de fabrication (avec DOS510, DOS591, DOS595, AFC010)
> *Titre dans le source :* « Dossier : Historique compo » (Yves Buret, octobre 2011) ; écran : « Historique compo ».
> *Cartographie :* « Dossier : Historique compo », actif, 62 jours d'usage.

## Synopsis

DOSAFC affiche, pour un dossier de fabrication, **un enregistrement d'outillage par article géré en stock** du dossier : n° de box, format fini (3 cotes), jusqu'à 5 **fers à dorer** et 5 **outils de gaufrage**, référence client et **date du BAT découpe**. Ces données sont l'**historique de fiche de composition** : table **AFC020**, une ligne par dossier + n° de ligne AB0020.

Quand le dossier n'a pas encore d'historique pour une ligne, le programme **pré-remplit** l'outillage, selon le paramètre société `DOS006.PUBOX` (« box sur fiche compo ou article ») :
- à partir de l'**article** (box, réf. imprimée, format, outils SPF025) ;
- ou à partir du **dernier dossier** qui a utilisé la même fiche de composition.

L'écran permet aussi de saisir les **4 e-mails d'envoi du BAG** du dossier (ABCONTB) et d'ouvrir la **fiche de composition** de l'article (programme AFC010). À la validation F9, toutes les lignes AFC020 du dossier sont **supprimées puis réécrites**.

## Appelants et contexte d'appel

| Appelant | Contexte | Lignes |
|---|---|---|
| **DOS510** (tableau de bord du dossier), probable | DOSAFC n'est nommé dans aucun source lu. Il reçoit `PAR1`/`PAR2` comme les chapitres de DOS510, dont la liste est paramétrée en données (`DOS005.PDONnn`, voir DOS510.md R1). À confirmer par une lecture de DOS005. | — |
| **DOS210** (« Cons° des dossiers : gestion des sous-parties »), probable | DOSAFC passe en **consultation** (ind. 20) quand `JOB = 'DOS210'`. Source DOS210 absent de `x:\NP11SRC\temp`. | DOSAFC l. 416 |
| DOS500 (référence) | Commentaire : la reprise de l'historique compo en renouvellement de dossier « est déjà prévue dans le DOSAFC ». L'ancien code de recopie AFC020 est mis en commentaire. | DOS500 l. 5567-5600 |

La recherche de `DOSAFC` dans les `*.rpgle`/`*.clp` de `x:\NP11SRC\temp` a été **interrompue avant la fin**. Elle n'a trouvé que le commentaire de DOS500. La cartographie liste aussi `DOSAFCYB` et `DOSAFCCPY`, deux copies du programme. Les projets WinDev n'ont pas été examinés.

**Paramètres** (`*ENTRY`, l. 362-364) :
- `PAR1` (256 c.) : société `PSOC` (1-4), `JOB` (201-210), `APPEL`, `PENSEI`, `PCPGEN`, `RETLST`, `TYPGM` *(l. 73-82)* ;
- `PAR2` (256 c.) : société `TSOC`, dossier `TDOSS` (5-9), clé `TDCLE` (10) *(l. 84-88)*.
- **Retour :** aucun. `PAR2` n'a pas de zone retour ; F3 et F12 sortent sans rien poser *(l. 482-485)*.

## Écrans et enchaînement

| Format | Rôle |
|---|---|
| `DOSAFCC1` / `DOSAFC01` | Sous-fichier (2 lignes d'écran par article, 7 par page, 140 au plus). En-tête : société, dossier et clé, désignation `CCDES1`. Ligne 1 : option, article et indice (ou réf. imprimée avec F11), format (3 cotes), fer à dorer 1, gaufrage 1, `*` s'il existe plus de 2 fers ou plus de 2 gaufrages. Ligne 2 : box, « Bat le », fer 2, gaufrage 2. Fers et gaufrages 3 à 5, réf. client, n° de fiche et n° de ligne sont cachés. Article en **rouge** si la fiche de composition n'existe pas dans AFC010 (ind. 10). *(DDS l. 35-166)* |
| `DOSAFC31` | Pied : F3 Exit, F4 Invite, F9 Valider, F11 Vue article / Réf. imprimée, F12 Annuler, F13 Email ; message `LMSG`. *(DDS l. 170-187)* |
| `DOSAFC02` | Fenêtre option **D** (détail) : n° de fiche, article et indice, box, 3 cotes, réf. client, date « Bat découpe le », 5 fers à dorer, 5 gaufrages. *(DDS l. 189-294)* |
| `DOSAFC03` | Fenêtre F13 « E-mail d'envoi du BAG » : e-mail du contact du dossier (protégé) + 4 e-mails saisissables. *(DDS l. 296-337)* |

```mermaid
flowchart TD
    A([DOS510 chapitre / DOS210 consultation]) --> I[AA0007 + DOS006.PUBOX + AB001 + contact PRT051 + ABCONTB]
    I --> L[SPCHAR : lignes AB0020 articles stockés + AFC020, pré-remplissage]
    L -->|aucun article stocké| Z([Fin silencieuse])
    L --> S[DOSAFCC1 — Historique compo]
    S -->|Entrée| C[SPCTL : contrôles] --> S
    C -->|option D| W2[DOSAFC02 — Détail outillage] -->|Entrée : contrôles outils| S
    C -->|option F, PUBOX=1| AFC[AFC010 — Fiche de composition] --> S
    S -->|F4| R[POU050R outils / PRT051R2 contacts] --> S
    S -->|F11| S
    S -->|F13| W3[DOSAFC03 — E-mails BAG] --> S
    S -->|F9, hors consultation| V[SPCTL puis SPVAL : ABCONTB + DELETE/réécriture AFC020] --> F([Fin])
    S -->|F3 / F12| F2([Fin sans enregistrer])
```

## Règles métier

- **R1. Mode consultation.** Si `JOB = 'DOS210'`, l'indicateur 20 est allumé. Toutes les zones sont alors protégées, F9 est ignoré (`N20*INKI`) et aucun contrôle ne lève d'erreur (chaque contrôle teste `*in20 = *off`). L'option F ouvre AFC010 en visualisation (`Tappel3 = 'O'`). *(l. 416, 488, 739 ; DDS ind. 20)*
- **R2. Paramètre PUBOX (DOS006 : « box sur FC ou art »).** Il vaut `'2'` par défaut, puis prend la valeur de DOS006 si la société y a une ligne. *(SPENV l. 1621-1622)*
  - `'1'` : box et outillage portés par la **fiche de composition**. Un article sans fiche (`ANFICO = 0`) est refusé (ind. 60, ART0032). L'option F (fiche compo) est disponible.
  - `'2'` : box et outillage portés par l'**article**. L'option F est effacée sans message.

  *(l. 722-754)*
- **R3. Lignes affichées (curseur VUE1).** Le curseur lit les lignes **AB0020** du dossier dont l'article est **géré en stock** (`SPF010.ASTK = 'O'`), avec en jointure externe l'historique AFC020 de la même ligne (dossier, clé, `LALIG`), triées par n° de ligne. **Une seule ligne par article + indice** est retenue : la première rencontrée (table `TART` de 100 postes). S'il n'y a aucune ligne, le programme se termine sans message. *(l. 369-383, 441-445, 1094-1126)*
- **R4. N° de fiche affiché.** C'est la fiche **actuelle** de l'article (`SPF010.ANFICO`), et non celle de l'historique (`RNFICO`). *(l. 1130-1132, 1153)*
- **R5. Pré-remplissage d'une ligne sans historique** (indicateur nul `ind1 < 0`, sous-routine `RechDossier`) *(l. 1134-1139, 1173-1291)*.
  - **PUBOX = 2 (article)** :
    - fers et gaufrages repris des outils de l'article (**SPF025**, `AOOUT`), classés d'après la destination de l'outil (**FOU010.DGDEST**) : `D` va en fer à dorer, `G`/`R`/`E`/`A` en gaufrage, 5 de chaque au plus. Un outil inconnu de FOU010 est ignoré ;
    - box = `ANBOX`, réf. client = `ARFIMP` (réf. imprimée), format = `ALRFF`/`AHAFF`/`A3COTE`.

    *(l. 1175-1210)*
  - **PUBOX = 1 (fiche compo)** :
    - (VUE2) dernier historique AFC020 (`FDCREA` décroissant) de la **même fiche et du même article + indice**, tous dossiers confondus ;
    - à défaut (VUEssArt), dernier historique de la même fiche sur un **autre dossier**, sans condition d'article.

    Box, réf. client, fers, gaufrages, format et date BAT sont recopiés. *(l. 385-411, 1213-1288)*
- **R6. Date du BAT découpe.** Affichée au format JJMMAA. Elle n'est reprise que si `RNFICO > 0` : elle vient de l'historique, ou du pré-remplissage VUE2/VUEssArt. Elle reste vide en PUBOX = 2. *(l. 1144-1148)*
- **R7. Indicateur « + » (`SFPLUS = '*'`).** Il signale plus de 2 fers à dorer **ou** plus de 2 gaufrages, c'est-à-dire des outils qui ne se voient que dans la fenêtre de détail. *(SpCompte l. 1295-1323)*
- **R8. Article en rouge.** La fiche de composition `SFFICO` est absente d'**AFC010**. *(SpFico l. 1327-1334)*
- **R9. Options** (valeurs `' ' D F`, DDS l. 37) :

| Opt. | Effet | Lignes |
|---|---|---|
| D | Ouvre la fenêtre DOSAFC02 avec la ligne. À l'Entrée, contrôle des 10 outils (R11), puis recopie dans le sous-fichier. L'enregistrement n'a lieu qu'à F9. | 1037-1050, 583-638 |
| F | Si PUBOX = 1 : appel **AFC010** (fiche de composition) avec société, n° de fiche, article et indice, visualisation si consultation. Un retour `'3'` donne l'erreur 63 GEN0074. Si PUBOX = 2 : option effacée. | 734-754 |

- **R10. Contrôles des outils dans le sous-fichier.** Les outils visibles (fer 1 et 2, gaufrage 1 et 2) doivent exister dans FOU010 et avoir la bonne destination :
  - fer : `DGDEST = 'D'` ;
  - gaufrage : `DGDEST ∈ {G, R, E, A}`.

  Pour les outils cachés (3 à 5), seule la destination d'un outil **existant** est contrôlée. Le message est construit en clair (« L'outil N° n n'est pas destiné à la dorure / au gaufrage, affichez le détail de la ligne ») et ne **bloque qu'à F9** : à l'Entrée, c'est un simple avertissement. *(l. 803-1033)*
- **R11. Contrôles de la fenêtre détail.** Les 5 fers et les 5 gaufrages sont contrôlés : existence dans FOU010 et destination, avec les mêmes règles que R10. *(ECR02 l. 583-621)*
- **R12. F11.** Bascule l'affichage de la colonne article entre le code article et la **réf. client** (`SFREFC`, libellée « Réf imprimé »). L'indice est masqué en vue réf. *(l. 498-524 ; DDS l. 46, 157-160)*
- **R13. E-mails d'envoi du BAG (F13).**
  - **Chargement.** Les 4 e-mails viennent d'**ABCONTB** (clé société, dossier, clé). L'e-mail du **contact du dossier** est affiché en lecture seule : c'est `PRT051.CNEMAI` de l'interlocuteur `AB001.CCNINT`, cherché d'abord sur le nom complet, puis sur la partie après le premier blanc. *(l. 422-438)*
  - **Contrôle.** Un e-mail saisi ne peut être ni celui du contact, ni un doublon d'un autre e-mail saisi (ind. 61-64, ADR0009). *(ECR03 l. 668-694)*
  - **F4.** Recherche des contacts du client (`PRT051R2`, filtre `G` = contacts BAG `CNBAGC = 'O'`). *(l. 1499-1531)*
  - **Enregistrement.** Seulement à F9, et seulement si les e-mails ont changé : écriture ou mise à jour d'ABCONTB. *(SPVAL l. 1562-1567)*
- **R14. Validation F9** *(l. 488-495, SPVAL l. 1560-1608)*.
  1. Contrôles SPCTL (R2, R9, R10, et l'existence de la fiche dans AFC010 : ind. 64, DOS0065, uniquement à F9). La moindre erreur bloque.
  2. ABCONTB (R13).
  3. **`DELETE FROM AFC020`** pour tout le dossier (société, dossier, clé). Le commentaire explique ce choix : « pour éviter les enregistrements qui restent avec mauvaise fiche compo ou mauvais n° de ligne ».
  4. **Réécriture d'une ligne AFC020 par ligne du sous-fichier** : n° de ligne AB0020 `LALIG`, fiche `RNFICO` = fiche actuelle de l'article, date de création `FDCREA` = date du jour du travail, date BAT convertie sur 8 chiffres (pivot : `AA < 34` donne 20AA, sinon 19AA ; 0 si vide).
  5. Fin du programme.

## Contrôles et validations

| Écran | Champ | Contrôle | Ind. / message | Lignes |
|---|---|---|---|---|
| DOSAFC01 | Ligne | Article sans fiche de composition (`ANFICO = 0`) alors que PUBOX = 1 | 60 ART0032 | 722-731 |
| DOSAFC01 | Option F | Fiche verrouillée par un autre travail (retour AFC010 = `'3'`) | 63 GEN0074 | 742-748 |
| DOSAFC01 | Ligne (F9) | Fiche de composition absente d'AFC010 | 64 DOS0065 | 756-765 |
| DOSAFC01 | Bat le | Date valide (PRTDAT, retour 1) | 62 DAT0001 | 787-801 |
| DOSAFC01 | Fer 1 / Fer 2 | Existe dans FOU010 | 69 / 71 OUT0004 | 803-814, 856-867 |
| DOSAFC01 | Fer 1 / Fer 2 | Destination `D` | 65 / 67 OUT0002 | 816-824, 869-877 |
| DOSAFC01 | Gaufrage 1 / 2 | Existe dans FOU010 | 70 / 72 OUT0004 | 828-839, 881-892 |
| DOSAFC01 | Gaufrage 1 / 2 | Destination G, R, E ou A | 66 / 68 OUT0003 | 841-852, 894-904 |
| DOSAFC01 | Fers / gaufrages 3-5 | Destination (si l'outil existe) ; bloquant à F9 seulement | `LMSG` en clair | 909-1033 |
| DOSAFC02 | Fer n (1-5) | Existe / destination `D` | 60-64 OUT0004 / 65-69 OUT0002 | 585-600 |
| DOSAFC02 | Gaufrage n (1-5) | Existe / destination G, R, E, A | 70-74 OUT0004 / 75-79 OUT0003 | 602-619 |
| DOSAFC03 | E-mail n (1-4) | Différent de l'e-mail du contact et des autres e-mails | 61-64 ADR0009 | 671-694 |

Le contrôle « box obligatoire » (ind. 61, GEN0001) est **mis en commentaire** *(l. 779-785)*. Les textes des messages PRTMSG ne figurent pas dans les sources lues.

## Tables

| Table | Accès | Usage |
|---|---|---|
| AA0007 | Lecture | Société ; arrêt si absente (l. 1614-1619) |
| DOS006 | Lecture | `PUBOX` (box sur fiche compo ou article) |
| AB001 | Lecture | Désignation `CCDES1`, interlocuteur `CCNINT`, `RGEN`/`RCLI` du client |
| PRT051L1 | Lecture | E-mail du contact du dossier |
| AB0020 (SQL) | Lecture | Lignes articles du dossier |
| SPF010 (SQL) / SPF010L2 | Lecture | `ASTK`, `ANFICO`, `ANBOX`, `ARFIMP`, `ALRFF`/`AHAFF`/`A3COTE` |
| SPF025 | Lecture | Outils (dorure, gaufrage, grainage) de l'article (PUBOX = 2) |
| FOU010 | Lecture | Outil : existence et destination `DGDEST` |
| AFC010 | Lecture | Existence de la fiche de composition |
| AFC020 (SQL VUE2, VUEssArt) | Lecture | Dernier historique de la même fiche (pré-remplissage) |
| AFC020L1 | Déclarée | Aucune entrée/sortie : sert seulement de modèle de zones `wa_` |
| **AFC020** | **Suppression (SQL) et écriture** | Historique compo du dossier (réécriture complète à F9) |
| **ABCONTB** | **Écriture ou mise à jour** | 4 e-mails d'envoi du BAG du dossier |

Écriture indirecte : **AFC010** (fiche de composition), créée ou mise à jour par le programme AFC010 (option F).

**Autres utilisateurs** (cartographie `programmes_fichiers.csv`, `carto_tables.csv`) :
- **AFC020** (8 185 lignes, 17 programmes dont 8 écrivains) :
  - écriture : DOS500, DOS591 (suppression d'une ligne retirée), UTIAFC (génération des fiches compo), DOS305 (épuration) ;
  - lecture : éditions DOS510S4 (fiche compo Nortier) et DOS514P, exports ESKO JDF102/JDF104, JDF201 (lecture XML statut BAG) ;
  - projets WinDev : ControleOutillage, EtudeImposition, FormeDeDecoupe, GestionArticles, Historiquedossiers, TexteProcess.
- **ABCONTB** (5 010 lignes) :
  - écriture : DOS595 (BAG) ;
  - lecture : exports JDF101, JDF102B, JDF107, JDF109 (XML ESKO/Packz).

  La table porte aussi `F1ENVOI`, `F1SUIVI` et `F1NINT`, que DOSAFC ne renseigne pas.

## Appels IBM i

| Programme | Ce qu'il fait (à réécrire en natif) | Lignes |
|---|---|---|
| **AFC010** | **Mise à jour d'une fiche de composition** (KMN, 2011, 560 l.). Paramètres : société, n° de fiche, retour, visualisation O/N, article et indice. Il lit AFC010. Si la fiche est **verrouillée**, il rend `'3'` et s'arrête. Si elle est **absente**, il propose une fiche pré-remplie depuis l'article (client `AGEN`/`ACLI`, statut `ASTA1-3` selon le device DOS005). Si le paramètre CTP (`DOS006.PACTP = 'O'`) est actif, les noms de CTP sont proposés à partir du dernier dossier de type `CCOPT6 = '7'` : `fiche_dossierclé_R/_V`. Zones saisies : client (AA0003), statut (table AA0008 A1/A2/A3), recto seul O/N, CTP recto et verso, fiche de référence (doit exister), découpe, 2 désignations, 6 observations. F9 **écrit ou met à jour AFC010**. | 742 ; AFC010 l. 169-440 |
| **POU050R** | Recherche (F4) des outils FOU010 filtrés sur la destination `D` (dorure) ou `G` (gaufrage). | 1386, 1463 |
| **PRT051R2** | Recherche (F4) des contacts du client ; filtre `G` = contacts BAG (`CNBAGC = 'O'`). Renvoie l'e-mail. | 1508 |
| **PRTDAT** (CLP) | Contrôle d'une date (retour 1 = date incorrecte). | 791 |

## Anomalies relevées

1. **F9 avec une option F ou D saisie : validation sans contrôle complet.**
   - **Option F** : SPCTL appelle AFC010 puis sort (`LEAVESR`) sans allumer l'indicateur 35. SPVAL s'exécute alors, sans contrôler les lignes suivantes, ni aucune ligne dans la seconde boucle (dates, outils). *(l. 742-751, 488-494)*
   - **Option D** : à F9, elle ne fait que sortir de SPCTL (`fmt = 'E02'`, `LEAVESR`). La validation passe sans afficher la fenêtre et sans contrôler les lignes suivantes. *(l. 1037-1050)*
2. **Réécriture non transactionnelle.** AFC020 est vidé pour tout le dossier puis réécrit, sans contrôle de validation (commit). Un arrêt entre les deux étapes laisse le dossier sans historique. *(l. 1570-1605)*
3. **Historique perdu pour les lignes non affichées.** Le `DELETE` porte sur tout le dossier, mais seules les lignes affichées sont réécrites. Sont donc perdues :
   - la **2e ligne AB0020 et les suivantes d'un même article + indice** ;
   - les lignes d'**articles non stockés** (`ASTK ≠ 'O'`) ;
   - les lignes au-delà de 100 articles distincts dans `TART`.

   *(l. 1116-1126, 381, 1570-1574)*
4. **Fer à dorer 3 non repris** dans le pré-remplissage depuis un autre dossier (VUEssArt) : la ligne `movel wa_fcfad3 fcfad3` est absente (ligne 1268 vide). *(l. 1263-1280)*
5. **Gaufrage 4 : destinations E et A refusées**, alors qu'elles sont acceptées pour les autres positions. *(l. 975-976)*
6. **Outils cachés 3 à 5 inconnus non contrôlés** dans le sous-fichier (le test est conditionné par `N30`). Ils ne le sont que si l'utilisateur valide la fenêtre détail. *(l. 912, 932, 955, 975, 996, 1016)*
7. **Date BAT non reprise en PUBOX = 2.** `RNFICO` n'est pas alimenté par le pré-remplissage article. *(l. 1144, 1175-1210)*
8. **N° de fiche écrit = fiche actuelle de l'article**, même si l'historique portait une autre fiche : l'historique est réécrit avec la fiche courante. *(l. 1153, 1599)*
9. **Années codées en dur** : pivot 34 et siècle 19/20 pour la date BAT. *(l. 1591-1597)*
10. **Code mort** :
    - clés `KAFC20l1`, `KAFC020` et variable `wdate` inutilisées ; `CHAIN` AFC020 mis en commentaire (l. 1582) ;
    - table `TQTE` et DS `DSPP.ESOP` inutilisées ;
    - `UPDATE` AFC020 en commentaire (l. 1603) ;
    - contrôle « box obligatoire » en commentaire.
11. **Messages en dur** dans le programme (« L'outil N° … »), hors fichier de messages ; numéro d'outil sur 1 chiffre. *(l. 265-270)*

## Questions

1. Qui appelle réellement DOSAFC ? Est-ce un chapitre de `DOS005.PDONnn`, et pour quelles sociétés (Nortier : « fiche compo », exports ESKO) ? Où est le source de DOS210 ?
2. Quelle valeur `DOS006.PUBOX` prend-il selon les sociétés (1 = fiche compo, 2 = article) ? Le prototype doit-il gérer les deux modes ?
3. Les projets WinDev ControleOutillage, FormeDeDecoupe et Historiquedossiers écrivent-ils déjà AFC020 ? Si oui, l'écran Blazor doit-il remplacer DOSAFC ou ces projets ?
4. Faut-il garder la réécriture complète d'AFC020, qui perd l'historique des lignes en double et des articles non stockés (anomalie 3), ou passer à une mise à jour par n° de ligne AB0020 ?
5. Les e-mails d'envoi du BAG (ABCONTB) relèvent-ils de cet écran ou de la gestion BAG (DOS595 / CloudFlow) ?
6. Quels sont les textes des messages PRTMSG (ART0032, DOS0065, GEN0074, OUT0002-0004, ADR0009) ?
