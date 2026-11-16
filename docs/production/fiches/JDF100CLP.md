# JDF100CLP — Export du dossier de fabrication vers le flux PAO (JDF / XML)

> *Source :* `x:\NP11SRC\temp\JDF100CLP.clp` (102 l.) — *Type :* CLP, aiguilleur sans écran.
> Programmes appelés : `JDF102B.rpgle` (3 366 l.), `JDF106.rpgle` (1 056 l.), `JDF107.rpgle` (1 841 l.), `JDF108.rpgle` (435 l.), `JDF109.rpgle` (3 850 l.), commande Qshell `java -jar netjdf2.jar`.
> Retours : `JDF200CLP7.clp` → `JDF200V7.rpgle` (255 l.) → `JDF201V7.rpgle` (1 170 l.).
> *Date d'analyse :* 2026-11-13 — *Module cible :* ordres / dossiers de fabrication (avec DOS500S, DOS500, DOS510, DOS520, DOS591).
> Libellé IBM i : « EXPORT JDF XML Dossier ESKO ou DDM ou ETICONCEPT » (`carto_programmes.csv`).

## Synopsis & objectif

JDF100CLP envoie un dossier de fabrication au **système de flux prépresse (PAO)**. Il ne construit rien lui-même : il lit le type d'export reçu en paramètre (valeur du paramètre société `TYPE_EXPORT` de JDF005) et appelle le programme d'export propre à chaque client équipé.

Le mécanisme est toujours le même : **dépôt de fichiers dans un dossier surveillé (« hotfolder ») sur l'IFS**. Le système de flux consomme ces fichiers. Il dépose ensuite ses retours (statuts de BAG, lien Proofscope, vignettes JPEG) dans un autre dossier surveillé. Un travail permanent de l'IBM i lit ce dossier toutes les 60 secondes. Le programme ne fait ni appel HTTP, ni appel de service web, ni FTP. Les chemins des dossiers sont dans JDF005 et ne figurent pas dans le code.

| `TYPE_EXPORT` | Commentaire du source | Programme | Système en face (d'après les sources) |
|---|---|---|---|
| `JDF…` | — | `java -Djava.version=1.5 -jar netjdf2.jar <soc> <dossier> <clé>` lancé dans `/home/netprint/netjdf` (STRQSH) | Format JDF « historique ». Le source du jar n'est pas disponible. |
| `XML1` | « XML ESKO NORTIER » | **JDF102B** (« EXPORT HYBRID DU DOSSIER »), que le dossier soit de composition (`CCOPT6 = '7'`) ou non | **Hybrid Software** (Packz / CloudFlow). L'ancien export Esko JDF101 à JDF104 est commenté. |
| `XML2` | « XML ESKO FLEURET » | JDF106 (articles en BAG) | Esko |
| `XML3` | « XML ESKO INE » | JDF107 | Esko |
| `XML4` | « XML PACKZ SECUREX » | **JDF109** | Hybrid Software (Packz, retour Proofscope = CloudFlow) |
| `DDM` | « XML PACKZ SECUREX PRINTOR » | **JDF109** | idem |
| `ETICONCEPT` | « EXPORT ETICONCEPT MASUREL » | JDF108 : fichier texte dans `/Home/netprint/csv/<dossier><clé>-<date>-<heure>.txt` | Eticoncept |

D'après la cartographie, les programmes actifs sur 12 mois sont JDF100CLP, JDF100NAV, JDF109, JDF200V7, JDF201V7 et JDF200CLP7. Le compteur de JDF102B vaut 0, mais ces compteurs sont peu fiables (CLAUDE.md).

## Contexte d'appel

- **DOS510, commande 8 « Génération du JDF/XML pour le dossier »** (`DOS510.rpgle` l. 1057-1095, sous-programme `AppJdf100` l. 2979-3000). L'appel est refusé si `CCTAGS = 'D'`. DOS510 lit `JDF005 (soc, 'TYPE_EXPORT')` :
  - `DDM` avec `CCOP10 = 'O'` (dossier multi-site) : la fenêtre DOS51034 propose deux cases, « export XML » et « synchro ». La synchro écrit `SYN100` (`HTACT = 'OF'`, `HTSTAT = ' '`). L'export XML appelle JDF100CLP.
  - `XML1` sur un dossier qui n'est pas de composition : contrôle `CtrlEtude` avant l'appel. Il faut une étude ETU010E sur le dossier, aucun article inexistant (`ETU010D.EDAINEX = 'O'`), et l'imposition faite pour chaque colonne de forme (nombre de poses ETU010I = `POS(idx)`). Sinon, un message s'affiche et l'export n'a pas lieu.
  - Autres valeurs : appel direct.
- **WinDev EtudeEtiquettes (`FEN_SaisieNew.wdw`) et EtudeImposition (`FEN_Saisie.wdw`), bouton `BTN_ValiderExporter`** : la procédure `AppelJDF100NAV` lance `call <BibPgm>/JDF100NAV parm('<soc 4><dossier 5><clé 1><TypeExport 6><FORCE 5>')` par `QSYS2.QCMDEXC`. Avant l'appel, une requête sur AB009 vérifie si un article est encore en BAG. Si oui, l'écran demande « Voulez-vous forcer l'envoi ? » et envoie `FORCE`. **JDF100NAV ne traite que `XML4`** (→ JDF109). Il n'appelle pas JDF100CLP.
- **JDF201V7** (retour de BAG) rappelle **JDF109** de lui-même. Ce rappel a lieu quand le dernier BAG du dossier est validé, que `TYPE_EXPORT` vaut `XML4` ou `DDM` et qu'une étude existe (l. 336-351). Le fichier de production est alors renvoyé automatiquement.

**Paramètres de JDF100CLP** : `PAR1` (256 c.) : société pos. 1-4, dossier 5-9, clé 10 (JDF109 lit aussi `PFORCE` en 17-21). `PAR2` (256 c.) : `CCOPT6` (dossier de composition) en pos. 5, type d'export (50 c.) en 6-55. Aucune valeur de retour : toutes les erreurs sont absorbées par `MONMSG CPF0000`.

## Enchaînement

```mermaid
flowchart LR
  A[DOS510 cde 8] -->|PAR1 + PAR2 TYPE_EXPORT| B(JDF100CLP)
  W[WinDev Étude étiquette / imposition] -->|XML4| N(JDF100NAV) --> J109
  B -->|XML1| J102B[JDF102B]
  B -->|XML4, DDM| J109[JDF109]
  B -->|XML2 / XML3| J106[JDF106 / JDF107]
  B -->|ETICONCEPT| J108[JDF108]
  B -->|JDF| JAR[netjdf2.jar]
  J102B & J109 -->|.xml| HF[(Dossier surveillé IFS<br/>JDF005 HOTFOLDER_*)]
  HF --> FLUX[Hybrid CloudFlow / Packz]
  FLUX -->|XML statut BAG, JPEG| HB[(JDF005 HOTFOLDER_BAG)]
  HB --> P[JDF200CLP7 boucle 60 s] --> J200[JDF200V7] --> J201[JDF201V7]
  J201 -->|AB009, SPF010.APROOFS, SPF019, AB001.CCOP12| DB[(NP11F)]
  J201 -->|dernier BAG OK| J109
```

## Format et contenu des échanges

### Fichier « job » envoyé (JDF102B, JDF109)

- Construit avec l'API XML de l'IBM i (`QXML4PR560` : DOM, puis `QxmlOpenNewOutputStream`) et déclaré en UTF-8. Un fichier du même nom est d'abord supprimé (`RMVLNK`).
- **Nom** : `<PVALUE>/<dossier 6 c.>-<client>.xml`. Pour JDF102B, le préfixe est `hybrid_` et `PVALUE = JDF005 'HOTFOLDER_COMPO_HYBRID'`. Pour JDF109, `PVALUE = 'HOTFOLDER_OF'`. Quand l'imposition étiquette est intégrée, JDF109 nomme le fichier `<dossier>-impo-<client>.xml`.
- Les accents sont retirés à la main par `XLATE` (é→e, è→e, à→a, ç→c, °→espace…) sur le nom du client, la désignation, les observations et le suivi.

Structure (balises exactes de JDF102B ; les ajouts de JDF109 sont en commentaire) :

```xml
<?xml version="1.0" encoding="UTF-8"?>
<JOBS>
 <createJobParameters>
  <OfNumero>{dossier+clé}</OfNumero>
  <ClientID>{AB001.RCLI}</ClientID>
  <ClientNom>{AA0003.CNOM sans accents}</ClientNom>
  <ClientMot>{CMODIR}</ClientMot>
  <Interlocuteur>{AB001.CCNINT}</Interlocuteur>          <!-- si renseigné -->
  <DueDate>{AAAA-MM-JJ}T00:00:00</DueDate>              <!-- CCDTLA/M/J -->
  <SiteProduction>{NDSITE}</SiteProduction>             <!-- si renseigné -->
  <Numerique>Oui|Non</Numerique>                        <!-- clé dossier = '3' -->
  <TypeProduit>ETUI|ETIQUETTE|AUTRE</TypeProduit>      <!-- AA0009.TTPRED blanc / '1' / autre -->
  <!-- JDF109 : <Categorie> -->
  <LigneNom>Unique|Multiple</LigneNom>
  <OFStatut>En Production|En BAG</OFStatut>
  <SuiviPar>{nom fabricant AI00}</SuiviPar>
  <CommandeNumero>{dossier commande + clé}</CommandeNumero>
  <TypeBAT>Mail|WebCenter|ADV</TypeBAT>                 <!-- F1ENVOI 1/2/3 -->
  <Emails_Client><Email>…</Email>…</Emails_Client>      <!-- PRT051.CNEMAI + ABCONTB.CBMAIL1..4 -->
  <Emails_Interne><Email>…</Email>…</Emails_Interne>    <!-- AI00.ACMEL fabricant, B000.IEMAIL représentant -->

  <!-- CAS 1 : au moins un article en BAG (et pas FORCE) -> un bloc par article stocké (SPF010.ASTK='O') -->
  <Article>
   <ArticleID/><Indice/><TraceARD>{ANBOX}</TraceARD><LigneNom>{libellé ligne de produit AA0008}</LigneNom>
   <RV>oui|non</RV><Designation/>
   <ABH>{L}x{H}x{cote}</ABH> | <LargeurFF/><HauteurFF/>   <!-- étui ou format étiquette -->
   <!-- JDF109 : <TexteCommercial/><Norme/><Produit/> -->
   <ClientRef>{ARFIMP}</ClientRef><FicheCompo>{ANFICO}</FicheCompo>
   <Statut>Valide|En BAG|Modification</Statut><AncienneRef/><ObservationBAT/>
   <CommandeNetprint/><CommandeClient>{CCREFC}</CommandeClient>
   <QuantiteCommandee>{somme NEG100.DNQTEC}</QuantiteCommandee><dateLivraison>{J-M-AAAA}</dateLivraison>
   <!-- jusqu'à 24 balises « données de fab » : noms dans MOD070.TXML(i), valeurs AB0071/AB0072/SPF071 -->
   <SensEnroulement/>
   <DescriptifPapier><Elements><Element><numero/><Sorte/><SousSorte/>
     <SupportMatiere/><SupportColle/><SupportProtecteur/></Element></Elements></DescriptifPapier>
  </Article>

  <!-- CAS 2a : étui, pas de BAG -> planches de l'étude ETU010 -->
  <PlancheMontant>{nb planches}</PlancheMontant><PlancheList>{noms séparés par ,}</PlancheList>
  <Article> … <PlancheNumero/><CartonLargeur/><CartonHauteur/><Presse_R/><Presse_V/>
     <SupportStat1/><SupportStat2/><SupportStat3/><FormeDecoupeNumero/><FormePince/></Article>

  <!-- CAS 2b : étiquette, pas de BAG -> imposition de l'étude ETE010 -->
  <IMPO>
   <Laize1Pose/><Avance1Pose/><Outil/><NbMachines/><Machines>{codes séparés par ,}</Machines>
   <NbPosesLaize/><NbPosesLaizeOutil/><NbPosesAvance/><EspaceLaize/><EspaceAvance/><DeveloppeOutil/>
   <Montage><NumeroMontage/><Quantite/>
     <Article><ArticleID/><TypeFabrication>M|A</TypeFabrication><SensEnroulement/>
       <Observation/><Inverse>OUI|NON</Inverse></Article></Montage>
  </IMPO>
 </createJobParameters>
</JOBS>
```

- **Correspondance des presses** (JDF102B `choixSection`, section `F3SECP`) : `XL1`→XL106, `607`→XL75, `702`→702, `X27`→702/XL106, `X72`→XL106/702, `627`→702/XL75, `672`→XL75/702, `671`→XL75/XL106, `673`→XL106/XL75. Sans verso (`F3CVO = 0`), `Presse_V` vaut « - ». Ces codes sont **en dur**.
- **Statut BAG d'un article** (`SPBAG`) : dernière ligne AB009 de l'article. L'article est « en BAG » si `F9ACT` est blanc, si `F9ACT = 'M'` ou si `F9DTR = 0`.

### Fichiers d'imposition « step-and-repeat » (étui, sans BAG)

Un fichier par colonne de forme de découpe (FDD ≠ 999999) : `<PVALUE>/<dossier>-<forme>-<planche>_R.xml`, plus `_V.xml` s'il y a un verso. Le contenu est écrit en texte brut (pas par l'API XML), une ligne par pose ETU010I (triée par `EINPOSE`) :

```xml
<?xml version="1.0" encoding="UTF-8"?><snr>
<station><pdf>{article}-{indice}_r</pdf><traceARD>{ANBOX}</traceARD><pose>{n}</pose></station>
</snr>
```

Au verso d'un article sans verso (`ARECTOS = 'O'`), le PDF vaut `Verso_vide_V.pdf`.

### Retours lus (JDF200V7 → JDF201V7)

`JDF200CLP7` tourne en boucle sous contrôle de validation (`STRCMTCTL`, journal `NP11JRN/JRN`, créé par JDFJRN) : `CALL JDF200V7`, `COMMIT`, attente de 60 s (`DLYJOB`). JDF200V7 parcourt les dossiers JDF005 `HOTFOLDER_BAG` (→ JDF201V7), `HOTFOLDER_COMMANDE_FRN` (→ JDF202) et `HOTFOLDER_BOX` (→ JDF203). Un fichier lu sans erreur (`PRET = '0'`) est supprimé (`unlink`). Un fichier en erreur reste dans le dossier et il est relu à chaque passage.

| Fichier reçu | Balises lues | Effet |
|---|---|---|
| `*.jpg / *.jpeg` (nom = code article) | — | Image insérée ou mise à jour dans `SPF019.AIMAGE` (`get_Blob_From_File`) |
| XML, `TYPE_EXPORT = XML1` | `FichierNom`, `DossierCompoID`, `Statut`, `Date` | AB009 : `BAG_soumis` (envoi), `BAG_ok` → `F9ACT = 'O'`, `F9DTR = date` ; `BAG_modification` → `F9ACT = 'M'` |
| XML, autres types | `ArticleID`, `Indice`, `OFNumero`, `Statut`, `Proofscope` (XML4), `Date` | AB009 : `BAG_envoye` → `F9DTER` ; `BAG_recu_ok` → `F9ACT = 'O'` + `F9DTR` + événement `RBAT` (TRTMSG, travail DOS595) ; `BAG_recu_modif` → `F9ACT = 'M'`. Lien Proofscope → `SPF010.APROOFS` |
| Après chaque XML | — | Si plus aucun article n'est en BAG et que `CCOP12` est blanc : `AB001.CCOP12 = '2'` (pas d'étude) ou `'3'` (étude présente). Pour XML4/DDM, rappel de JDF109 ; puis appel de DIR200 |

## Tables lues / écrites

| Table | JDF102B | JDF109 | JDF201V7 | Rôle |
|---|---|---|---|---|
| JDF005 | L | L | L | Paramètres société : `TYPE_EXPORT`, `HOTFOLDER_*`, `CHEMIN_XML` |
| AB001 / AB0020 / ABCONTB / AB0014 / AB003 / AB0071 / AB0072 | L | L, **AB001 E** (`CCOP12 = '4'`) | **E** (`CCOP12`) | Dossier, lignes articles, contacts, éléments, données de fab |
| AB009 | L | L | **E** (ajout et mise à jour) | Historique BAG par article |
| AA0003, AA0008, AA0009, AE0004, DOS005, DOS020, PRT051, B000, AI00 | L | L | partiel | Client, tables, catégorie, sous-sorte, natures, contacts, représentant, fabricant |
| SPF010 / SPF071 / SPF027 | L | L | **E** (`APROOFS`) | Articles |
| SPF019 | — | — | **E** | Image de l'article |
| ETU010E/D/I, FDD010 | L | L | — | Étude étui, poses, forme de découpe |
| ETE010E/D/I, FOU001, MOD020, MOD070 | L | L, **E** | **E** | Étude étiquette. JDF109 et JDF201V7 créent une « Etude Automatique » (`spGenEtude`) si elle manque et si `PETEAUT = 'O'` |
| NEG100, C800F | L (SQL) | L | — | Quantités commandées, date de livraison |
| SYN100 | — | — | — | Écrite par **DOS510** (DDM multi-site), pas par JDF100CLP |

## Paramètres et emplacements

- **Chemins** : table `JDF005` (clé `RSOC` + `PTYPE`, valeur `PVALUE` sur 120 c., 16 lignes), utilisée aussi par les projets WinDev EtudeEtiquettes et EtudeImposition. Clés vues dans le code : `TYPE_EXPORT`, `HOTFOLDER_COMPO_HYBRID`, `HOTFOLDER_OF`, `HOTFOLDER_COMPO`, `HOTFOLDER_OF_PLANCHE`, `HOTFOLDER_COMPO_SOLDE`, `HOTFOLDER_OF_SOLDE`, `HOTFOLDER_BAG`, `HOTFOLDER_COMMANDE_FRN`, `HOTFOLDER_BOX`, `CHEMIN_XML`. Les valeurs n'ont pas été lues (aucun accès à la base pendant cette analyse).
- **En dur** : `/home/netprint/netjdf/netjdf2.jar`, `/Home/netprint/csv/` (Eticoncept), codes presses (XL106, XL75, 702).
- **Pas de mot de passe ni d'adresse réseau** dans JDF100CLP ni dans les programmes d'export. `JDFFTP` (non appelé par cette chaîne) réécrit seulement la 6ᵉ ligne d'un membre source de script FTP avec un nom de fichier. Les identifiants FTP éventuels se trouveraient dans ce membre, qui n'a pas été lu.

## Anomalies relevées

1. **Erreurs invisibles** : `MONMSG CPF0000` partout et aucun code retour. DOS510 n'est averti que si le CL lui-même plante. La branche `XML1` d'un dossier de composition (`COMPO = '7'`) n'a même pas de MONMSG après `CALL JDF102B`.
2. Les branches `XML1` composition et non-composition sont identiques (JDF102B dans les deux cas).
3. **JDF102B `LDPArticles`** : les trois `WHENEQ '1'` font que seul `ASTA1` est pris en compte, quel que soit `EDDEV8`. `LigneNom` Unique/Multiple peut donc être faux.
4. `ComposeTexte` : les deux branches recto (`ARECTOS = 'O'` ou non) écrivent la même chose.
5. `TypeBAT` sort vide si `F1ENVOI` ne vaut ni 1, ni 2, ni 3. `dateLivraison` n'est pas complétée par des zéros (`J-M-AAAA`), alors que `DueDate` est au format ISO.
6. Retrait des accents fait à la main, incomplet selon les zones (ü, ë, œ… non traités ; `Interlocuteur` non traité).
7. Un « export » qui **écrit** : JDF109 met `CCOP12 = '4'` et peut créer une étude étiquette complète. JDF102B ouvre ETU010E/ETE010E en mise à jour sans les modifier.
8. Retour : un fichier en erreur n'est jamais déplacé. Il est relu toutes les 60 s sans fin.
9. `JDF` : un jar Java 1.5 dont le source n'a pas été trouvé.
10. Deux points d'entrée divergents : WinDev passe par JDF100NAV (XML4 seulement, avec FORCE), le 5250 par JDF100CLP (tous les types, sans FORCE explicite).

## Questions

1. Quelles sont les valeurs actuelles de `JDF005` (TYPE_EXPORT par société, chemins des hotfolders) sur l'IBM i de test et en production ? Quels clients utilisent encore `JDF`, `XML2`, `XML3` et `ETICONCEPT` ?
2. Le dossier surveillé est-il un partage monté sur l'IFS (NetServer / NFS) côté serveur CloudFlow ? Le prototype pourra-t-il écrire directement dans ce partage ?
3. Le format `createJobParameters` est-il défini par un workflow CloudFlow d'Axilog, qu'il faut garder à l'identique ? Existe-t-il un XSD ou un exemple réel de fichier ?
4. Que contient `PAR1` en positions 17-21 lors d'un appel par DOS510 (`PFORCE` lu par JDF109) ?
5. Que signifient `CCOP12` (2, 3, 4 = statut d'avancement PAO ?) et `PETEAUT` (origine non trouvée dans JDF109) ?
6. Pour la réécriture : faut-il garder le dépôt de fichiers et la scrutation des retours, ou passer par l'API REST de CloudFlow ?

## Références

- `JDF100CLP.clp` l. 33-80 ; `JDF100NAV.clp` ; `DOS510.rpgle` l. 1057-1095, 2979-3000, `CtrlEtude`.
- `JDF102B.rpgle` : MAIN l. 663-797, en-tête l. 890-1115, BAG l. 1121-1200, e-mails l. 1207-1283, articles l. 1289-1572, planches l. 1579-1924, étiquette l. 1929-2316, papiers l. 2385-2580, fichiers de poses l. 2586-2760, sortie l. 2761-2830.
- `JDF109.rpgle` : MAIN l. 710-880, `spGenEtude` l. 2325-2425, `CCOP12` l. 2071.
- `JDF200CLP7.clp`, `JDF200V7.rpgle`, `JDF201V7.rpgle` (balises l. 554-946, AB009 l. 727-1041, APROOFS l. 1049, rappel JDF109 l. 336-351, RBAT l. 1066-1087).
- `JDF005.pf` ; `D:\docs\Netprint\cartographie-db2\carto_programmes.csv`, `sources\NP11\appels_sources.csv`, `carto_tables.csv` (AB009, JDF005).
- WinDev : `D:\Mes Projets\EtudeEtiquettes\FEN_SaisieNew.wdw` l. 6322-6387, 8029-8060 ; `D:\Mes Projets\EtudeImposition\FEN_Saisie.wdw` l. 7242-7255, 8820-8850.
