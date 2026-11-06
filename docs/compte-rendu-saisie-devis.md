# Compte rendu — Saisie d'un devis : analyse et plan

*Analyse du 02/11/2026, sans code. À valider avant développement.*

## 1. Décisions de départ (Julien, 02/11/2026)

| Sujet | Choix |
|---|---|
| Moteur de calcul | **Port en .NET 10 du C# Devis2017**, avec les corrections trouvées pendant le port WinDev 2026, puis confrontation à DEV100 au centime. **DEV100 fait foi.** |
| Premier parcours | **Modifier un devis existant**. Copier et Nouvelle version réutilisent ensuite le même écran. |
| Écran | **Onglets + bandeau de prix fixe** : PR, PV mini, PV conseillé et PV remis, toujours visibles et recalculés. |

## 2. Sources analysées

| Source | Contenu utile |
|---|---|
| **Devis2017** (`C:\SAAS\Outils\Devis2017`, C# .NET 4.8) | 93 fichiers, ~21 000 lignes, dont : **Model** ~3 500 lignes (Devis, ElementDevis, LigneFabrication, Base, ParametrageDevis, Support…) ; **BLL** ~3 000 (DevisBLL 1 300 : TraiteElement, valorisation A/B ; Precalculs, RechercheTableau, ElementCalculBLL, ValidationElement, RecapPresenter, LivraisonPresenter) ; **DAL** ~4 500 (DevisDB 1 320, ParametrageDevisRepository 1 050 et 12 autres) ; **14 fichiers de tests** (valorisation, précalculs, tableaux, réponses, meilleur papier…) ; UI WinForms/DevExpress ~7 000 lignes, **non reprise**. |
| **Specs spec-kit 001 à 017** | Le « quoi » formalisé : saisie et calcul, onglets, contrôles de l'en-tête, livraison, étapes, entête d'élément, hypothèses, récap et prix remis, texte libre, actions de la liste, validation des éléments, filtre papier. |
| **Port WinDev 2026** (`C:\SAAS\Outils\ConsultationDevis\docs\changelog-decisions.md`, 3 400 lignes) | Bilans des sprints 5 à 9 et **corrections métier** découvertes en confrontant le C# au RPG (§ 4). |
| **Rétro-doc DEV100** (`Devis2017\doc\architecture_DEV100`) | Glossaire, 22 fiches d'écran, 3 fiches de calcul, architecture des classes, verrouillage PRTLCK. |
| **DEV100.rpgle** (`SchemaBase\sources AS400\NP11`) | Référence pour les zones absentes du C# (§ 5). |

## 3. Ce que fait le moteur Devis2017 (à porter)

1. **Chargement du paramétrage** (`AppService.LoadContext`) : 14 caches par société (paramètres généraux, types de produit, machines, matières, rubriques et liens machine, modèles de lignes, tableaux de calcul, normes…). Dans le prototype, ce sera un **cache serveur par société** (`IMemoryCache`), chargé à la première ouverture d'un devis.
2. **Chargement d'un devis** : D5000F (en-tête), D60001 (éléments, 138 colonnes), D60001P/R (rubriques), D60002 (lignes de fabrication, 75 colonnes), D6001C (coloris), D60003, D50001 (transport), D50002 (texte technique), D50009 (coefficients).
3. **TraiteElement**, le hub du calcul par élément, en 6 blocs :
   - constitution des lignes d'impression ;
   - poses et format de tirage ;
   - recalcul des cadences (bloc 3) ;
   - gâche automatique (bloc 4) ;
   - valorisation de l'impression ;
   - constitution du détail à partir des liens rubrique / machine.

   Il s'appuie sur **25 précalculs** (NPQ plaques, NLA lavages, NPO poses, CAR, SU1/SU2 surfaces…), sur les **tableaux de calcul** H000F (abaques) et sur la **substitution des réponses** aux questions.
4. **Valorisation** : base 100, puis méthode **A** (frais généraux par poste) ou **B** (coefficient global + commission par paliers), puis PV mini / conseillé, puis récap.
5. **Hypothèses de quantité** : clonage et revalorisation.
6. **Sauvegarde** : D5000F en INSERT ou UPDATE ; les sous-tables (D60001, P/R, D60002…) sont supprimées puis réinsérées, dans une transaction.

## 4. Corrections du port WinDev à intégrer dès le départ

| # | Correction | Impact |
|---|---|---|
| W1 | `DDPRMA` / `DDPRMO` sont des **taux horaires** (machine / main-d'œuvre), pas des valeurs | valorisation des opérations |
| W2 | Précalculs **NPQ / NLA** : le nombre de plaques ou de lavages saisi (DDPQDF / DDCLDF) **remplace** le calcul, il ne s'y ajoute pas | nombre de plaques et de lavages |
| W3 | **CAR** = hauteur **+ 6** (le C# faisait − 6) | cartonnage |
| W4 | `DDSENS` = **type d'élément** métier, pas le sens de fibre | mapping D60001 |
| W5 | `*IN13` = groupe de type de produit (plat avec pli / continu), pas un mode | règles d'affichage et de calcul |
| W6 | **Colonnes écrites mais pas relues** : par exemple `DDATEL` (atelier) perdu à la resauvegarde. Toute donnée calculée doit aussi être relue au chargement. | perte silencieuse de données |
| W7 | Cycle de vie complet des **pseudo-éléments 31 / 32** (Prépresse / Façonnage) | lignes hors élément |
| W8 | **11 précalculs** absents du C# portés depuis DEV100 (ETU, FOU, POC, FAU, BCO, TR, ML…) | lignes à zéro sinon |
| W9 | `TraitementPrecalculs` doit accepter les lignes d'impression sans rubrique parente | résultats à zéro sinon |
| W10 | Conversions d'épaisseur EP1 / EP2 / EP3 exactes, unité d'épaisseur sur l'élément | poids, cartonnage |

## 5. Ce que le C# ne fait pas (DEV100 fait foi)

| # | Zone | Pour « Modifier » | Pour « Créer » |
|---|---|---|---|
| R1 | Recalcul des cadences (bloc 3) | nécessaire si l'on change quantité ou machine | nécessaire |
| R2 | **Gâche automatique par étape** (`SPGAcetape`, option TPGACA du type de produit) | idem | nécessaire |
| R3 | **Déduction papier ↔ machine ↔ poses** (papier non codé 999999) | seulement si l'on change le papier | **cœur de la création** |
| R4 | Récap papier (écran D4) : prix des papiers non codés, conditionnement | utile | nécessaire |
| R5 | Saisie en pouces et 1/6 de pouce (bobine) | si clients concernés | idem |
| R6 | Coefficients D50009 pré-remplis depuis DEV042 | lecture déjà faite (lot A) | à la création |
| R7 | **Verrou PRTLCK** : DEV100 pose un verrou à l'ouverture d'un devis en modification | **indispensable** pour cohabiter avec DEV100 | idem |
| R8 | Numérotation AA00082 non atomique | — | à sécuriser |

## 6. Le point clé : un contrôle « à blanc » avant toute écriture

Les devis modifiés seront relus par DEV100 et par la consultation. Le moteur doit donc donner **les mêmes chiffres que DEV100** avant d'écrire quoi que ce soit.

Je propose un premier livrable sans écriture :

> **Recalcul à blanc** : on charge un devis réel, on le recalcule avec le moteur porté sans rien changer, puis on compare ligne par ligne et colonne par colonne avec ce que DEV100 a enregistré (DDVALO, DDRSQT, DEPRA, DEPR, DEPVM, DEPVC…). L'écart doit être de 0,00 €.

Ce contrôle servira de :

- **golden master** : à rejouer automatiquement sur 10 à 20 devis de référence à chaque évolution du moteur ;
- **filet de sécurité** : la modification ne sera ouverte en écriture que sur les types de devis dont le recalcul à blanc est exact.

## 7. Plan proposé, par lots

| Lot | Contenu | Écriture DB2 |
|---|---|---|
| **S1 — Modèle et chargement** | Modèle C# (.NET 10, sans DevExpress) ; chargement complet d'un devis et du paramétrage (cache par société) ; projet de tests `NetPrint.Modules.Ventes.Tests` avec les 14 fichiers de tests Devis2017 portés en xUnit | non |
| **S2 — Moteur + recalcul à blanc** | TraiteElement, précalculs, tableaux, réponses, valorisation A/B, récap ; corrections W1 à W10 ; écran **« Contrôle du calcul »** (devis → écarts moteur / DEV100) ; golden master sur les devis de référence | non |
| **S3 — Écran de saisie (simulation)** | Onglets **En-tête** (Général, Livraison), **Éléments** (entête, papier, rubriques et étapes), **Fabrication** (lignes O/M/S), **Hypothèses**, **Récap** ; bandeau de prix fixe ; recalcul à chaque modification ; explications ⓘ ; pas d'enregistrement | non |
| **S4 — Enregistrement** | Verrou PRTLCK à l'ouverture ; transaction (si les tables sont journalisées) ; suppression et réinsertion des sous-tables comme le C# ; contrôle d'accès simultané ; puis **Copier** et **Nouvelle version** (numérotation AA00082 sécurisée) | **oui** |
| **S5 — Créer et zones DEV100** | Recalcul des cadences, gâche automatique, déduction papier / poses, récap papier, pouces 1/6 ; carte **Créer** ; **Renouveler** et **Réactualiser** | oui |

Chaque lot suit le même cycle : compte rendu → validation → code → compilation chez toi → essais.

Architecture dans le prototype :

- **moteur** dans `Ventes/Moteur/`, C# pur, sans accès à la base, donc testable ;
- **chargement et écriture** dans `Ventes/Donnees/` ;
- **écrans** dans `Ventes/Ecrans/Devis/Saisie/`.

Le moteur ne dépend que du modèle. C'est la même règle d'architecture que pour le reste du prototype.

## 8. Questions avant le lot S1

1. **Devis de référence** : peux-tu me donner 10 à 20 devis réels variés, avec leurs n°/version/hypothèse ? Il faudrait couvrir :
   - les méthodes A et B ;
   - des devis en feuille et en bobine ;
   - des devis à 1 élément et à plusieurs ;
   - de la sous-traitance, des matières, des pseudo-éléments 31 / 32 ;
   - plusieurs hypothèses ;
   - un devis avec papier non codé.

   Sinon, je les choisis automatiquement dans la base de test selon ces critères.
2. **Journalisation** des autres tables écrites (D60001P, D60001R, D50002, D6001C, D60003, AA00082) : peux-tu lancer la même requête `QSYS2.OBJECT_STATISTICS` que pour la décomposition ? Cela décidera de la transaction du lot S4.
3. **Verrou PRTLCK** : confirmes-tu que DEV100 le pose bien sur `D5000F` avec la clé `SSSSCDDDDDVH`, et que la consultation WinDev le respecte ?
4. **Pouces 1/6** (R5) : des clients actuels font-ils des devis en pouces ? Sinon, je reporte.
5. **Corrections WinDev** : le journal s'arrête au 23/06/2026. Des corrections ont-elles été faites ensuite, ailleurs que dans ce journal ?

## 9. Réponses de Julien (02/11/2026)

1. **Devis de référence** : je les choisis moi-même dans la base de test, à l'aide de critères écrits en SQL. Ce sera au lot S2, avec l'écran « Contrôle du calcul ».
2. **Journalisation** des autres tables : inconnue. Au lot S4, le service la vérifiera au moment d'enregistrer (requête `QSYS2.OBJECT_STATISTICS`) : transaction si toutes les tables sont journalisées, sinon écriture contrôlée.
3. **PRTLCK** confirmé :
   - au clic sur « Saisie », on crée une entrée avec le profil et le fichier (la référence du devis) ;
   - si un autre utilisateur veut modifier le même devis, la présence de cette entrée lui refuse l'accès ;
   - à la validation ou à l'abandon, on supprime l'entrée.

   Le format exact de la clé (`PLCLE`) sera vérifié au lot S4, en lisant PRTLCK pendant qu'un devis est ouvert dans DEV100.
4. **Pas de devis en pouces** : la zone R5 est abandonnée.
5. **Aucune correction du moteur** en dehors du journal WinDev.

## 10. Lot S1 : découpage et choix techniques

Le lot S1 est livré en trois parties, compilées l'une après l'autre :

| Partie | Contenu |
|---|---|
| **S1a** | **Modèle** : les 17 classes de `Net.Axilog.Model`, reprises telles quelles dans `Ventes/Moteur/Modele` (espace de noms `NetPrint.Modules.Ventes.Moteur.Modele`). `ThreadedBindingList` n'est pas reprise (inutilisée). Les **5 fichiers de tests du modèle** sont portés de NUnit vers xUnit dans `tests/NetPrint.Modules.Ventes.Tests/MoteurDevis`. |
| S1b | **Référentiel de calcul** (les 14 caches de `AppService.LoadContext`) : une classe d'instance par société au lieu des classes statiques de Devis2017, gardée en cache serveur, et chargée par `Donnees/ReferentielDevisDb2` en SQL paramétré. |
| S1c | **Chargement d'un devis** (port de `DevisDB.GetDevisById`) avec les colonnes « écrites mais non relues » corrigées : DDNTRG, DETXGA, DEFRAC / DEMOIS / DEFATL ≠ DEFAC, DDBCK, DDFRN, DDPGAV, DDNSEQ, DDPERF, DDPERV, DDSENS (type d'élément), DDUNEPAI, DDATEL. Il est accompagné d'un **test d'intégration** `[FactDb2]` sur un devis de la société 8. |

Choix techniques :

- **Le modèle est repris sans réécriture**, à l'espace de noms près. Cela limite le risque d'écart avec Devis2017, qui sert d'oracle. Les corrections métier seront marquées « CORRECTION » dans le code.
- **Plus de données statiques** : Devis2017 gardait le paramétrage dans des classes statiques, ce qui est impossible dans une application web à plusieurs utilisateurs et plusieurs sociétés. Le référentiel devient un objet par société, transmis au moteur.
- **Accès DB2** : ODBC et SQL paramétré, comme le reste du prototype, à la place du pilote `IBM.Data.DB2.iSeries`. Les noms de tables sont préfixés par la bibliothèque `Db2:Bibliotheque`.
- **Le moteur reste dans l'assemblage Ventes**, dans l'espace de noms `Moteur` et non dans un projet à part. Un projet `NetPrint.Modules.Ventes.Moteur` serait refusé par la règle d'architecture « un module ne référence que les Contrats des autres ».

**S1a livré le 02/11/2026 (à compiler).**

**S1b livré le 02/11/2026 (à compiler).** Fichiers :

- `Moteur/ReferentielDevis.cs` : référentiel d'une société. Il contient les listes et les méthodes `Get…` des repositories Devis2017, sous les mêmes noms et avec le même comportement, ainsi que la liste des **anomalies** (références introuvables, chargements en erreur).
- `Donnees/ReferentielDevisDb2.cs` : les 14 chargements, dans l'ordre de Devis2017, avec les mêmes requêtes et lectures par position. Il comprend un lecteur `LecteurDb2` qui reproduit la sémantique du pilote IBM : les blancs ne sont pas retirés, et les nombres sont convertis quel que soit le type DB2.
- `Services/ReferentielsDevis.cs` : cache par société, rechargé après 30 minutes.
- `tests/.../MoteurDevis/ReferentielDevisDb2Tests.cs` : deux tests d'intégration `[FactDb2]` sur la société d'essai (chargement sans erreur, règle de calcul présente sur chaque ligne modèle).

Écarts avec Devis2017, tous marqués « CORRECTION » dans le code :

- une date de tarif matière invalide n'arrête plus le chargement des matières ;
- une réponse prédéfinie (E300B) rattachée à une question sans libellé est ignorée, alors que Devis2017 plantait et perdait toutes les réponses suivantes ;
- `GetTableauRubrique` renvoie null au lieu de lever une exception quand aucun tableau ne correspond.


**S1c livré le 02/11/2026 (à compiler).** Fichiers :

- `Donnees/ChargementDevisDb2.cs` : port de `DevisDB.GetDevisById`, `ChargeRubriquesChoisiesElement` et des deux chargements du texte libre (D50004 et D60004). Les requêtes et les lectures par position sont celles de Devis2017, en SQL paramétré. Il renvoie un `DevisCharge`, ou null si le devis n'existe pas.
- `Moteur/DevisCharge.cs` : le devis chargé, avec deux compléments.
  - Les **valeurs calculées par DEV100**, qui serviront d'oracle au recalcul à blanc du lot S2 :
    - en-tête : DEPRA, les frais DEMFG à DEMFMA, DEPR, DEPVM, DEPVC, DEPVR et DEPOIP ;
    - par élément : DDNTR, DDNTRG, DDNML, DDPDSP et DDPA ;
    - par ligne : DDRSQT, DDRSMP, DDVALO, DDPRMA et DDPRMO.
  - La liste des **anomalies** de chargement.
- `Moteur/Modele/LigneFabrication.cs` : ajout de `NumeroLigne` (DDLIG). Il permet de rapprocher chaque ligne recalculée de la ligne de DEV100.
- `tests/.../MoteurDevis/ChargementDevisDb2Tests.cs` : deux tests `[FactDb2]`, en lecture seule.
  - Le premier charge les 10 devis les plus récents de la société 8 qui ont des éléments et des lignes. Il affiche, pour chacun, les éléments, les lignes et les anomalies dans la sortie du test.
  - Le second vérifie qu'un devis inexistant renvoie null.
- `VentesModule.cs` : enregistrement de `ChargementDevisDb2`.

Écarts avec Devis2017, tous marqués « CORRECTION » dans le code :

- **Le type de coût du devis est respecté.** Devis2017 ne lisait que RCOUT = 'C'. Les jointures D6001C et D50002 portent aussi sur RCOUT.
- **Colonnes de D60001 relues.** Elles existaient dans le modèle mais Devis2017 ne les lisait jamais : DDBCK, DDCOUL, DDPROV, DDLRFP/DDHAFP, DDPLI, DDDOUG, DDFOND, DDLOUH, DDFRN, DDUA, DDPA, DDCOMM, DDEPAIS, DDGRAM, DDSORT, DDSSOR et DDOPT1 à DDOP19.
- **Options DEOPT1 à DEOPT4 de D5000F** recopiées aussi dans Option1 à Option4.
- **Unité de vente** (DEUNIT) recherchée sans les blancs de fin, comme les codes du référentiel.
- **Rubrique introuvable** ou rubrique sans lien machine utilisable : Devis2017 plantait (`Single`). Une anomalie est maintenant notée et le chargement continue.
- **Dates invalides** (création, demande, proposition) ignorées sans exception.

Reportés au lot S4 (écriture) : DDPERF, DDPERV et DDATEL n'ont pas de propriété dans le modèle C#. Ils devront être relus et réécrits tels quels pour ne pas les perdre à la sauvegarde. C'est le bug DDATEL rencontré sur le port WinDev (devis 14262/0/1).

**Point à surveiller au lot S2 :** Devis2017 valorise les opérations avec le taux horaire **actuel** de l'opération machine, et non avec le DDPRMA enregistré. Le recalcul à blanc d'un ancien devis peut donc s'écarter de DEV100 pour cette seule raison. La comparaison distinguera les écarts de taux des écarts de calcul.

## 11. Lot S2a : moteur de calcul et recalcul à blanc

### 11.1 Ce que l'analyse de DEV100 a changé

Les sources RPG sont disponibles dans `Outils/SchemaBase/sources AS400/NP11` (`DEV100`, `PRECALC`, `DEV105`). Je les ai lues pour les zones où « DEV100 fait foi ». Quatre constats :

1. **Précalculs : le RPG est porté directement.** Les Precalculs de Devis2017 étaient incomplets : 12 codes manquaient (NCA, NCC, REG, NFC, NLC, ETU, FOU, POC, FAU, BCO, CBO, NCB). D'autres étaient faux :
   - NCP vaut 1 en continu et le nombre de feuillets en plat (et non la refente) ;
   - CAR utilise hauteur + 6, arrondi ;
   - F01 à F04 suivent les règles continu / plat.

   Le port WinDev contenait aussi des erreurs :
   - les formules d'emballage reprenaient le commentaire du RPG et non son calcul : ETU = 2 × h + 3e côté + 80, et non « 2b + h + 110 » ;
   - NPQ / NLA en continu : pour les éléments au-delà du premier, le RPG prend toujours la saisie DDPQDF / DDCLDF, même à 0.

   Enfin, **une boîte n'est remplacée par le précalcul que si elle vaut 0**, alors que Devis2017 écrasait toujours la saisie.
2. **`*IN13`** vaut « plat » quand le type de produit (TTYPDT) est 4, 5 ou 6, « continu » sinon. Le RPG le confirme (`TTYPDT COMP '4'/'5'/'6' 13`), et le port WinDev l'avait déjà relevé.
3. **Tableaux de calcul (TABMAC)** : DEV100 enchaîne les tableaux CAD, RED, R01 à R05, SEU, LIM, DIV et QTE pour la cadence des opérations, ce que Devis2017 ne fait pas. Ce n'est pas porté dans S2a : le recalcul à blanc dira si c'est nécessaire.
4. **Pied du devis** : DEV100 calcule le PRA, les frais et les PV avec les vecteurs `V(…)`. Le pied de Devis2017 n'en est qu'une approximation : il lui manque les frais annexes, la majoration « quantité juste », la seconde formule des frais de stockage, la méthode C, etc. Correspondance des colonnes :

   | Colonne | Vecteur DEV100 | Contenu |
   |---|---|---|
   | DEPRA | `V(40)` | port + papier + matières + sous-traitance + ateliers |
   | DEPR | `V(31)` | prix de revient |
   | DEPVM | `V(32)` | PV mini |
   | DEPVC | `V(33)` | PV conseillé |
   | DEMFG | `V(30)` | frais généraux |
   | DEMCO | `V(44)` | frais commerciaux |

   **Proposition : porter le pied directement depuis DEV100** (l. 9930 à 10420) au lot S2c. Dans S2a, seuls DEPRA, DEPOIP et DEMFMA sont comparés « pour de vrai » ; le reste est indicatif.

### 11.2 Livré (à compiler)

- `Moteur/Precalculs.cs` : port de PRECALC, avec les 37 codes. Résultats tronqués à 3 décimales comme la zone RPG `PRECAL`. Rang DEV100 de l'élément : 31 → 16 et 32 → 17.
- `Moteur/CriteresTableau.cs` : critères des tableaux (port de RechercheTableau), avec NF, CA et UC ajoutés. E1 à E3 reprennent les conversions EP1 à EP3.
- `Moteur/MoteurDevis.cs` : port de `DevisBLL` (TraiteElement, tableaux, précalculs, réponses, ValoriseDevis, méthodes A et B), avec des anomalies au lieu de plantages. Corrections :
  - les réductions de cadence sont maintenant prises en compte (Devis2017 ignorait le résultat de `Concat`) ;
  - les lignes de prépresse et de façonnage sont comptées dans la valorisation ;
  - une rubrique sans lien machine n'arrête plus la gâche automatique.
- `Moteur/RecalculABlanc.cs` : recalcul et comparaison avec DEV100, en deux modes.
  - **Lignes** : on garde les boîtes enregistrées et on contrôle les formules et les quantités.
  - **Complet** : on refait aussi les réponses, les tableaux, les précalculs et la gâche automatique.

  Une opération est valorisée aux taux actuels et aussi aux taux enregistrés (DDPRMA + DDPRMO). Les comparaisons se font à la précision de la base.
- `Services/ControleCalculDevis.cs` : charge, recalcule et compare, pour le futur écran « Contrôle du calcul ».
- Modèle et chargement : DDPQDF, DDCLDF et DDVIR (élément) ; TPPERB (perte de bobine, pour NCB) ; DDBASE et les 5 boîtes enregistrées de chaque ligne.
- Tests :
  - `PrecalculsTests` (sans base) : formules vérifiées sur le RPG ;
  - `RecalculABlancDb2Tests` (`[FactDb2]`, lecture seule) : le golden master. Il **mesure** les écarts sur les 10 devis récents de la société 8 et les écrit dans la sortie du test. Il n'échoue que si le recalcul plante.

### 11.3 Suite proposée

- **S2b** : lire la sortie du golden master (modes Lignes puis Complet), classer les écarts et corriger, en confrontant à DEV105 (le calcul RPG des lignes) quand l'écart vient d'une formule.
- **S2c** : port du pied de DEV100 (PRA, frais, commission, PR et PV, méthodes A, B, C et F).
- **S2d** : écran « Contrôle du calcul » (fiche devis → recalcul à blanc, écarts surlignés).

### 11.4 Première mesure du golden master (02/11/2026)

Résultat brut : 10 devis, 202 lignes, 63 en écart. Les modes Lignes et Complet donnent **exactement le même résultat** : les réponses, les tableaux et les précalculs retrouvent les boîtes enregistrées. Tous les écarts viennent donc des **formules et des quantités**.

**1. Le jeu de test était faux pour 7 devis sur 10.** Ces devis ont été enregistrés par le port WinDev, pas par DEV100 : DEPRA, DDNML et DDPDSP sont à 0, et les résultats sont arrondis à 2 décimales au lieu de 3. Le golden master ne retient désormais que les devis dont DEPRA est renseigné, soit les 20 plus récents.

**2. Sur les devis calculés par DEV100** (15449 à 15452), les écarts ont quatre causes, toutes expliquées par le RPG :

| Écart observé | Cause | Référence DEV100 |
|---|---|---|
| Tours 1312 contre 1313 ; poids élément 210,228 contre 210,324 | Gâche variable **tronquée** dans DEV100 (1250 × 1,05 = 1312,5 → 1312), **arrondie au-dessus** dans Devis2017 | CALNTR : `E4NTR = E4NTRH + GACPRO`, zone entière |
| Base exemplaires 10 500 contre 10 000 (et 40 950 contre 39 000) | Gâche **progressive par étape** : base = quantité × TNPGAV / 100 + TNPERF, alors que Devis2017 ignore la gâche sur les exemplaires | SPPROP, cas CCQTEX |
| Matières au poids (E1, E2, SP) : base 415,641 contre 396 | Poids calculé sur les tours **avec gâche variable** (E4NTR), contre les tours utiles dans Devis2017 | SPPROP + CALNTR (poids par format) |
| DEPOIP 124,69 contre 210,32 | DEPOIP est le poids des tours « quantité » (E4NTR), **sans** la gâche fixe | CALNTR |

Il y a aussi deux sous-traitances **non codées** (S 999) qui ne sont pas calculées : 1 387,50 € sur le devis 15449. Le prix est saisi sur la ligne (DDPXF / DDPXFP) ; il faut les gérer.

Pour le devis 15450, la base est de 4 000 exemplaires pour DEV100 et 15 000 pour le recalcul. La quantité a sans doute été modifiée sans recalcul. Je le vérifierai.

**3. Pied du devis** : DEPVM et DEPVC sont enregistrés **par unité de vente**, pas pour la quantité (PV mini de 1 477 € pour un PR de 11 818 €). Les PV de Devis2017 ne sont donc pas comparables tels quels. À traiter dans S2c.

### 11.5 Plan S2b

Plutôt que de corriger les formules de Devis2017 une par une, **porter les routines DEV100 qui calculent les quantités et les bases** :

1. **CALNTR** : tours (E4NTRH, E4NTR tronqué, mille plus), métrage linéaire, surfaces et poids par format (fini, ouvert, tirage, papier), avec le coefficient de macule.
2. **SPPROP** : base de chaque ligne selon les drapeaux de la règle (exemplaires, métrage, tours, tours total, métrage en-tête, feuilles, conditionnement), avec la gâche progressive (TNPGAV, TNPERV, TNPERF : à relire dans D60002, DDPGAV / DDPERV / DDPERF), les éléments identiques et la proportion surface ou poids.
3. **CALO, CALM, CALS** : résultat et valeur des lignes, avec la précision et les arrondis du RPG, et les sous-traitances / matières non codées.
4. Ensuite seulement, **SPGAcetape** (gâche automatique) si le golden master le demande.

Ces routines remplacent `CalculeBases` et `CalculeResultat` du modèle Devis2017 dans le moteur. Le modèle reste en place pour la saisie.

### 11.6 Lot S2b livré (à compiler)

Mesure de départ, sur les 20 devis récents calculés par DEV100 : 435 lignes, **136 en écart**. Les modes Lignes et Complet donnent le même résultat.

**Port direct de DEV100** dans `Moteur/CalculDev100.cs`, avec la précision des zones RPG (troncature à chaque opération, arrondi seulement avec `(H)`) :

- **CALNTR** : tours, avec la gâche variable tronquée, mille plus, métrage linéaire avec et sans gâche, surfaces et poids par format (fini, ouvert, tirage, papier), macule, poids papier de l'élément. Le cumul **E9** (totaux du devis) sert aux lignes de prépresse et de façonnage.
- **SPPROP** : base de chaque ligne selon le type de base de la règle, avec :
  - la gâche progressive par ligne (DDPGAV, DDPERV, DDPERF) ;
  - les lignes « hors gâche » (section, matière, fournisseur) ;
  - la gâche fixe des opérations ;
  - les éléments identiques (DDFFXX) ;
  - la proportion surface ou poids.
- **CALO** : temps et cadence standard si la boîte est vide, abattement de cadence sur la première heure (CCABAC), temps minimum, résultat et valeur tronqués.
- **CALM** : coefficient enregistré (DDCOEF), arrondi à l'unité supérieure si la matière le demande (GCAL), matière non codée.
- **CALS** : prix fixe et/ou proportionnel, **sous-traitance non codée** au prix saisi.

**Bug corrigé dans le chargement du référentiel** (hérité de Devis2017) : les types de base « métrage de l'élément » (CCMLNT) et « métrage de l'en-tête » (CCMLEX) étaient inversés. Les lignes au métrage étaient calculées sur la hauteur du format fini du devis.

**Ajouts au modèle et au chargement** :

- règle : abattement de cadence (CCABAC) ;
- matière : arrondi à l'unité (GCAL) ;
- élément : DDTFON, DDFFXX, DDNTRM ;
- ligne : DDPGAV, DDPERV, DDPERF, DDCOEF.

**Recalcul à blanc** :

- Les lignes sont calculées par `CalculDev100`.
- **Mode Lignes** : tours et métrage enregistrés, pour contrôler SPPROP et CALO / CALM / CALS seuls. **Mode Complet** : quantités recalculées par CALNTR.
- Le rapport compare tours, mille plus, gâche fixe, métrage et poids de chaque élément (DEV100 / CALNTR).
- DEPOIP est comparé à Σ tours × poids de la feuille.

**Tests sans base** : `CalculDev100Tests` reprend des valeurs DEV100 réelles :

- 1312 tours ;
- 0,328 h et 82,65 € pour une ligne de roulage ;
- 14,78 € (troncature) ;
- base de 10 500 exemplaires avec gâche progressive ;
- sous-traitance non codée à 900 € et 487,50 €.

**Reste à porter** :

- le prix du papier (V(4)) ;
- le port (V(29)) ;
- le pied du devis (S2c) ;
- SPFMOU (format ouvert non saisi en plat) ;
- le poids papier quand la gâche fixe est nulle.

### 11.7 Mesure après S2b (02/11/2026)

| | Avant S2b | Après S2b |
|---|---|---|
| Lignes en écart (mode Lignes) | 136 / 435 | **24 / 435** |
| Devis sans aucun écart de ligne | 0 / 20 | **13 / 20** |

Tours, mille plus, gâche fixe, métrage et poids de CALNTR sont identiques à DEV100 sur tous les devis cohérents. Le poids papier DEPOIP l'est au centime près.

Analyse des 24 écarts restants :

1. **Bug de chargement Devis2017** : les lignes **hors rubrique** (rubrique 0, hors impression) étaient perdues, car rattachées à une rubrique jamais ajoutée à l'étape. Exemple : les deux sous-traitances non codées du devis 15449 (1 387,50 €). Corrigé : une rubrique « libre » par étape.
2. **Devis enregistrés par le port WinDev malgré DEPRA renseigné** (15430, 72380/0/3) : DDNTRM et DDNML à 0, résultats arrondis à 2 décimales. Le golden master exclut maintenant aussi les devis dont un élément a DDNTRM = 0.
3. **Données incohérentes** (15450, 15427) : les lignes ont été calculées pour une autre quantité que celle de l'en-tête (base 4 000 contre 15 000, 240 contre 1 555). La quantité a dû être modifiée sans recalcul. Ces devis ne peuvent pas être justes et restent signalés.
4. **Paramétrage modifié depuis le calcul** (15415, ligne 6) : le temps standard de l'opération 251153 vaut 0,15 h aujourd'hui, 0 au moment du calcul.
5. Corrections mineures :
   - métrage avec gâche en mode Lignes ;
   - poids papier d'un élément sans papier (DEV100 le calcule, seul le cumul E9 l'exclut) ;
   - DEPOIP tronqué.

**PRA (DEPRA)** : même sur les devis sans écart de ligne, il reste des écarts de 37 € à 109 €. Ils viennent de la **valorisation du papier** (encore celle de Devis2017) et du **port**, pas encore portés. C'est l'objet du lot suivant, avec le pied du devis (S2c).

### 11.8 Mesure finale de S2b et plan S2c

**Mesure** : 20 devis, 455 lignes, **15 devis justes au centime sur toutes leurs lignes**. Les 15 lignes en écart viennent toutes de trois devis qui ne relèvent pas du calcul :

- **15450** : lignes calculées pour 4 000 exemplaires, en-tête à 15 000.
- **15427** : lignes calculées pour 200 exemplaires, en-tête à 1 555. De plus, une ligne T2 vaut 48,33 € alors que DEV100 donne 48,32 € pour la même opération sur 15417 : ce devis a sans doute été réenregistré par le port WinDev (devis d'oracle du sprint 9).
- **15415** (3 hypothèses) : temps standard de l'opération 251153 modifié dans le paramétrage depuis le calcul.

**Le calcul des lignes est validé.** L'assertion « 0 écart » pourra être posée sur les devis cohérents.

**Plan S2c : pied du devis.** Source DEV100 : `SPPIED` (l. 9165), `SPRECA` (l. 9861), `CALTOX` (l. 10478), `REC250`, `SPCMAJ`.

- **S2c-1 : PRA (DEPRA = V(40))**
  - **Papier V(4)** : poids utilisé et poids acheté. En feuilles, coefficient d'achat `SPUACH`. En bobine, nombre de bobines entières : même formule que NCB. Prix d'achat DDPA dans l'unité DDUA, converti en kg par le programme `STO141B` (à lire). Fournitures client (provenance C) exclues. Le papier stocké est pris sans gâche.
  - **Port V(29)** : somme des montants de port des lignes de livraison (D50002 / DEV10018), ou barème transporteur (`SPCLAD`) si le port est à calculer.
  - **Ateliers V(9) à V(18)** : somme par atelier de résultat × (taux machine + taux main d'œuvre), **non tronquée** (zone 15,6), contrairement à la valeur de ligne DDVALO.
  - Matières V(5) et sous-traitance V(6) : sommes des valeurs de ligne.
- **S2c-2 : frais, PR et PV**
  - frais généraux par poste (méthodes A et C) ;
  - manutention ;
  - frais administratifs et frais annexes ;
  - majorations (escompte, ristourne, frais financiers, stockage selon les deux formules, conditions de règlement, quantité juste) ;
  - commission (`CALTOX`, `REC250` pour la méthode C) et honoraires ;
  - PR = V(31) ;
  - PV mini et conseillé (`TAUPVM` / `TAUPVC`), enregistrés **par unité de vente** ;
  - méthode B (`SPRECA`).
- **S2d** : écran « Contrôle du calcul ».

### 11.9 Lot S2c-1 livré (à compiler) : PRA

DEPRA = V(40) de DEV100 = port V(29) + papier V(4) + matières V(5) + sous-traitance V(6) + ateliers V(9) à V(18).

- **Ateliers, matières, sous-traitance** : les zones V de DEV100 sont en 15,2. Chaque addition tronque à 2 décimales, donc la somme d'un atelier est exactement la somme des valeurs de ligne (DDVALO). Une sous-traitance n'est comptée que si son résultat est positif.
- **Port** : somme des montants de port des lignes de livraison (D50001.DEMTP1). Pour un recalcul à blanc, c'est une donnée d'entrée. Le barème transporteur (SPCLAD) sera porté avec la saisie.
- **Papier** : port direct de `SPPIED` (l. 9195), dans `CalculDev100.Papier`.
  - Poids sans gâche R2 = tours × poids de la feuille. Poids avec gâche R1 = R2 × (1 + gâche fixe / tours).
  - **Poids acheté R3** :
    - en feuilles, unités de conditionnement entières (`SPUACH`) ;
    - en bobine, bobines entières : bobines pleines × longueur + reste, rapportés au métrage.
  - Prix d'achat (DDPA, dans l'unité DDUA) converti depuis le poids acheté par le port de **`STO141B`** : conversions KG → KG, M2, UN, ML, CM, CK, TO, RA, LM, en feuille ou en bobine, selon la table des conversions autorisées.
  - Valeur achetée V2. Papier stocké (DDHSTK = O, en feuilles) : valorisé sans le surplus d'achat. Fourniture client (provenance C) : non comptée.
- Chargement : DDHSTK (élément) et le port (D50001).
- Rapport : le PRA est décomposé (port enregistré, papier calculé, et papier DEV100 déduit du PRA pour localiser un écart).

### 11.10 Mesure S2c-1 et lot S2c-2 livré (à compiler)

**Mesure S2c-1** : le **PRA est juste au centime sur 15 devis sur 20**, port et papier compris (exemples : 15417 de 1 709,59 € à 48 231,41 €, 72380/0/4 à 17 839,47 €). Les écarts restants :

- 15415 : la ligne de paramétrage modifié (10,63 €) ;
- 15450 et 15427 : données incohérentes ;
- **15449 : papier −145,90 € (−1,5 %)**. C'est le seul écart réel. Le rapport détaille désormais le papier de chaque élément (feuille ou bobine, conditionnement, unité et prix d'achat, poids, valeurs) pour l'expliquer.

**S2c-2 : pied des méthodes A et F** (méthode de la société d'essai), port direct de SPPIED / SPRECA / CALTOX / PUINI, avec la précision des zones RPG :

- **Frais généraux V(30)** = manutention (poids acheté R(4) × DETFMA) + FG papier (V(3) × DETFG) + FG main d'œuvre, machine, sous-traitance, matière (V(8), V(7), V(6), V(5) × CKFG2 à 5) + frais administratifs (DETFAD). C'est ce que contient DEMFG.
- **CALTOX** :
  - taux des frais commerciaux = honoraires + commission (DETXHO + DETCO) ;
  - taux des majorations = escompte + frais financiers + conditions de règlement + stockage + ristourne ;
  - taux du PV conseillé = 1 / (1 + marge conseillée) − taux total.
- **PV conseillé V(33)** = (PRA + frais généraux + honoraires) / taux du PV conseillé. Les majorations V(43) et les frais commerciaux V(44) sont calculés sur ce PV.
- **Prix de revient V(31)** = PRA + frais généraux + majorations + frais commerciaux.
- **PV mini V(32)** = prix de revient × (1 + marge mini), en passant par le taux 1 / (1 + marge) tronqué à 4 décimales.
- **DEPVM / DEPVC** sont les PV **par unité de vente** (PUINI : × diviseur de l'unité / quantité, sauf forfait).
- Les taux sont ceux **enregistrés dans D5000F** (DETCO, DETFG, DETMGM, DETMGC, DETESC, DETRIS, DETMCR, DETFFI, DETFST, DETFMA, DETFAD, DETXHO, DEMTHO), comme les taux horaires des lignes. Seuls les FG main d'œuvre, machine, sous-traitance et matière viennent du paramétrage actuel (AA000Z).
- Non porté : méthodes B et C (le rapport reste indicatif pour ces sociétés), PV remis (méthode B), majoration « quantité juste » (B).

### 11.11 Première mesure du pied (S2c-2) et corrections

- **15416 juste au centime sur tout le pied** : frais généraux, ristourne, prix de revient, PV mini et PV conseillé par unité de vente. Son papier est en provenance S, donc hors frais généraux.
- Sur les autres devis, l'écart des frais généraux vaut **exactement 10 % du papier** : 1 396,12 € pour 13 961,29 € de papier sur 72380/0/4, 3 336,95 € pour 33 369,50 € sur 15417/0/9.
  - **Cause** : DEV100 ne renseigne jamais DETFG, DETMGM et DETMGC. Les zones `F5TFG`, `F5TMGM` et `F5TMGC` sont déclarées mais jamais alimentées, donc ces colonnes valent 0.
  - **Correction** : FG papier, PV mini et PV conseillé utilisent les coefficients de la société TFM(1), TFM(6) et TFM(7) (AA000Z), comme le RPG.
- **15452** : PV mini = PR × 1,25 dans DEV100, mais PV = PR sur 15417 et 72380. Les marges de la société devraient trancher. Le rapport affiche maintenant la quantité, l'unité de vente et son diviseur, les marges TFM(6) / TFM(7) et les taux enregistrés.
- **15449** : le facteur « par unité de vente » diffère (1/35 dans DEV100), à expliquer avec ce même détail. L'écart papier (−1,5 %) correspond à une gâche fixe d'environ 1 478 tours au lieu des 1 300 enregistrés (DDNTRG). C'est peut-être la gâche automatique (SPGAcetape), qui recalcule la gâche fixe au moment du pied. À confirmer.
- Les coefficients de marge par poste (F17, écran 23) sont un outil interactif : ils alimentent le PV remis et ne changent pas les PV mini / conseillé de la méthode A.

### 11.12 Mesure du pied après correction (02/11/2026)

- **Frais généraux (DEMFG) justes au centime sur tous les devis cohérents.** Les seuls écarts restants sont 15449 (le papier, voir plus bas), 15415 (le paramétrage modifié) et les devis incohérents (15450, 15427).
- **15452 et 15451 justes sur tout le pied** : frais généraux, ristourne, prix de revient, PV mini (1 477,27) et PV conseillé (1 571,98) par unité de vente, avec les marges actuelles de la société (TFM(6) = 25 %, TFM(7) = 33 %).
- **Sur les autres devis, DEV100 a calculé avec des marges à 0 %** : PV mini = PV conseillé = PR. Vérification sur 15417/0/1 :
  - PRA + FG = 1 709,59 + 320,75 = 2 030,34 € ;
  - divisé par (1 − 5,5 % de ristourne), cela donne 2 148,50 €, soit exactement le PR et le PV de DEV100 ;
  - ristourne : 118,16 €.

  Avec une marge à 0, le port donne donc le même résultat. Le moteur prend les marges dans la table société (AA000Z) **au moment du recalcul**, alors que DEV100 les a lues au moment du calcul. Elles ont dû passer de 0 à 25 / 33 % entre-temps, sans doute dans la bibliothèque de test partagée. **Question posée à Julien.**
- **15449** : quantité de l'en-tête 4 500. Or DEV100 a converti les PV par unité de vente comme pour 35 000 exemplaires (726,99 = PR / 35). Ce devis est donc lui aussi incohérent (quantité modifiée sans recalcul), ce qui explique aussi l'écart papier.

**Bilan S2 à ce stade** : lignes, quantités, PRA, frais généraux, PR et PV sont justes sur tous les devis cohérents dont les paramètres n'ont pas changé depuis le calcul. Restent les méthodes B et C, et l'écran « Contrôle du calcul » (S2d).

## 12. Lot S2d : écran « Contrôle du calcul » (livré, à compiler)

Julien, le 02/11 : les marges sont propres à chaque société. Sur la base de test, elles ont pu changer d'un devis à l'autre. Le calcul du pied est donc considéré comme validé.

- **Bouton « 🔎 Contrôle du calcul »** dans la barre de la fiche devis. Il ouvre une fenêtre qui recalcule le devis à blanc (lecture seule) et le compare au centime avec DEV100.
- **Bandeau** commun des fenêtres de la fiche (tiers, désignation). Société de la session et **restriction représentant**, comme les autres compléments.
- **Mode Lignes / Complet**, à choisir dans la fenêtre :
  - Lignes : boîtes, tours et métrage enregistrés, pour contrôler les formules ;
  - Complet : réponses, tableaux, précalculs, gâche et quantités recalculés, pour contrôler le paramétrage.
- **Synthèse** : nombre de lignes en écart, total des écarts, écart du PRA.
- **Pied du devis** : chaque montant avec sa colonne D5000F, la valeur DEV100, le recalcul et l'écart, surligné s'il y en a un. Les montants « indicatifs » (méthodes B et C non portées, décomposition du PRA) sont en italique.
- **Quantités des éléments** : tours, tours mille plus, gâche fixe, métrage et poids papier. Une seule valeur si elle est identique, « DEV100 / recalcul » en rouge sinon.
- **Lignes de fabrication** : base, résultat, valeur et écart, boîtes DEV100 et, en bulle, le détail avec la valeur aux taux actuels. Option « Seulement les écarts », cochée par défaut.
- **Anomalies et détail du calcul** (papier de chaque élément, paramètres du pied), dans un bloc dépliable.
- Fichiers :
  - `Ecrans/Devis/FenetreControleCalcul.razor` (nouveau) ;
  - `Services/ControleCalculDevis.cs` (société, droits, bandeau) ;
  - `FicheDevis.razor` (bouton) ;
  - `app.css` (styles).

## 13. Lot S3a : saisie d'un devis en simulation (livré, à compiler)

Décisions de Julien : S3a d'abord (Éléments, Fabrication, bandeau de prix), page dédiée, Git plus tard.

**Ouverture** : fenêtre Saisie, carte « Modifier » → page `/ventes/devis/{n}/{v}/{h}/{t}/saisie`. Même contrôle d'accès que la fiche (société de la session, représentant imposé). Rien n'est enregistré : l'enregistrement (verrou PRTLCK, transaction) est le lot S4.

**Livré**

| Fichier | Rôle |
|---|---|
| `Moteur/MoteurDevis.cs` | Deux crochets : `PrecalculsForces` (équivalent de `*IN31` : une donnée de l'élément lue par PRECALC a changé, les précalculs remplacent les boîtes même non nulles) et `BoiteSaisie` (boîte saisie à la main : ni les tableaux ni les précalculs ne l'écrasent). Sans crochet, comportement inchangé (golden master). |
| `Moteur/CalculDevis.cs` | Calcul complet en mémoire, même enchaînement que le recalcul « Complet » validé en S2 (TraiteElement, CALNTR, SPPROP, CALO/CALM/CALS, papier, pied A et F), sans comparaison. |
| `Services/SaisieDevisService.cs` | Ouverture, puis `SessionSaisieDevis` : devis en mémoire, valeurs d'origine (relevées après un premier calcul), boîtes saisies, réponses, taux du devis ou actuels, « Annuler les modifications », recalcul à chaque changement. |
| `Ecrans/Devis/PageSaisieDevis.razor` | Bandeau de prix fixe (quantité modifiable ; PRA, frais généraux, PR, PV mini et conseillé par unité de vente ; valeur DEV100 et écart avec l'origine), onglet Éléments (quantités, impression, formats, gâche ; tours, métrage, poids, papier en lecture), onglet Fabrication (réponses des rubriques, boîtes N T C Q D ; base, résultat, valeur). Valeurs modifiées surlignées, valeur d'origine en bulle. |
| `FenetreSaisie.razor`, `VentesModule.cs`, `app.css` | Navigation « Modifier », service scoped, styles. |

**Règles de saisie**
- Une boîte alimentée par une réponse se modifie par la réponse ; une boîte non utilisée par la règle n'est pas saisissable.
- Une boîte remise à sa valeur d'origine redevient calculée.
- Par défaut, les opérations sont valorisées aux taux enregistrés dans le devis (on retrouve DEV100 sans modification) ; la case « Taux horaires actuels » applique le paramétrage du jour.

**À tester** : ouvrir le devis 15452 → sans modification, le bandeau doit afficher les valeurs DEV100 (écart nul) ; changer la quantité, les poses ou une boîte et vérifier le recalcul ; « Annuler les modifications ».

**Limites connues** : celles du moteur (méthodes B et C, SPFMOU, barème du port, multi-cadence, CALCAD) ; changement de papier ou de machine : lot S3c.

## 14. Lot S4 : analyse de l'enregistrement (avant code)

### 14.1 Ce que fait DEV100 (sous-programme SPSOR)
- **D5000F** et **D50002** : `UPDATE` de l'enregistrement (ou `WRITE` à la création).
- **Toutes les sous-tables sont supprimées puis réécrites** depuis la mémoire du programme : D50001 (livraisons), D50003, D60001, D60001P, D60001R, D6001C, D60003, D60002, D60004 (textes), D50005 (frais annexes).
- Numérotation (création, copie) : fonction AS400 `getnum(société, 'ND' | 'DT')` ; nouvelle version / hypothèse : premier numéro libre dans D5000F.
- **DEV100 ne pose aucun verrou PRTLCK** (aucune référence dans DEV100 ni dans ses CL) : seul le verrou d'enregistrement de l'AS400, le temps de l'`UPDATE`. PRTLCK est utilisé par les dossiers (DOS510 : `PLFIC`, `PLCLE`, `PLPROF`). La convention devis existe dans la doc Devis2017 (§6) : `PLFIC = 'D5000F'`, `PLCLE = SSSSCDDDDDVH` (société sur 4, type, n° sur 5, version, hypothèse), insertion atomique (clé unique), libération seulement de son propre verrou.
- Conséquence : un utilisateur de DEV100 (5250) peut modifier le même devis sans voir notre verrou. Il faut donc aussi un **contrôle optimiste** au moment d'enregistrer.

### 14.2 Où sont les données modifiées en S3a
| Table | Colonnes |
|---|---|
| D5000F | DEQTED ; résultats DEPRA, DEMFG, DEMCO, DEMES, DEMRI, DEMCR, DEMFF, DEMFS, DEMFA, DEMFMA, DEPR, DEPVM, DEPVC, DEPOIP |
| D60001 | DDQTEE, DDIDEM, DDPOSE, DDPAGE, DDCRO, DDCVO, DDCBAS, DDVIR, DDPQDF, DDCLDF, DDLRFF, DDHAFF, DD3CFF, DDLRFT, DDHAFT, DDGACV, DDNTRG ; résultats DDNTR, DDNTRM, DDNML, DDPDSP |
| D60002 | DDNBR, DDTPS, DDCADH, DDQTED, DDDIV, DDRES1 à DDRES5 ; taux DDPRMA, DDPRMO ; résultats DDBASE, DDRSQT, DDRSMP, DDVALO |

La saisie S3a n'ajoute ni ne supprime aucune ligne : chaque ligne garde son n° (DDLIG).

### 14.3 Proposition
- **Découpage** : S4a = enregistrer la modification d'un devis (verrou, contrôle, écriture) ; S4b = Nouvelle version et Copier (copie des lignes par `INSERT … SELECT`, numérotation par `getnum`).
- **Écriture ciblée** : `UPDATE` des seules colonnes ci-dessus, ligne par ligne (clé devis + RELMT + DDLIG), plutôt que la suppression / réinsertion de DEV100, qui exigerait de connaître toutes les colonnes de 10 tables. Le reste du devis n'est pas touché.
- **Verrou PRTLCK** à l'ouverture de la page (refus avec le profil détenteur), libéré à l'enregistrement, à l'abandon et à la fermeture du circuit Blazor ; verrou repris si c'est le même profil (plantage précédent).
- **Contrôle optimiste** : juste avant d'écrire, relecture des valeurs enregistrées (D5000F, D60001, D60002) et comparaison avec celles lues à l'ouverture ; si elles ont changé, enregistrement refusé.
- **Transaction** si D5000F, D60001 et D60002 sont journalisées (vérifié par `QSYS2.OBJECT_STATISTICS` au premier enregistrement) ; sinon, écriture contrôlée (le nombre de lignes mises à jour doit correspondre) et message clair en cas d'échec partiel.
- **Garde-fou base partagée** et **quantité du devis** : à décider (questions ci-dessous).

### 14.4 Réponses de Julien et lot S4a livré (à compiler)
Réponses : UPDATE ciblé ; **aucune restriction** de devis ni de société (base de test) ; enregistrement **bloqué si la quantité du devis a changé** (livraisons) ; S4a puis S4b.

| Fichier | Rôle |
|---|---|
| `Donnees/EnregistrementDevisDb2.cs` (nouveau) | Verrou PRTLCK (pose atomique, réentrant pour le même profil, libération de son seul verrou) ; empreinte SHA-256 des colonnes lues ou écrites (D5000F, D60001, D60002) ; enregistrement dans une transaction : verrou toujours détenu, empreinte inchangée, puis UPDATE ligne par ligne (chacun doit toucher exactement une ligne, sinon annulation) ; verrou libéré après validation. |
| `Services/SaisieDevisService.cs` | Ouverture : verrou, puis empreinte **avant** le chargement ; si un autre profil détient le verrou, la saisie s'ouvre en simulation. `EnregistrerAsync` (message clair en cas de refus), `LibererAsync`. `SessionSaisieDevis.RaisonNonEnregistrable` et `Ecriture()`. |
| `Moteur/CalculDevis.cs` | Poids papier DEPOIP ajouté au résultat (même formule que le contrôle du calcul). |
| `PageSaisieDevis.razor` | Badge « En saisie » / « Simulation », alerte « en cours de modification par … », bouton Enregistrer (bulle = raison s'il est grisé), confirmation, retour à la fiche après enregistrement ; verrou libéré au retour et à la fermeture de la page ou du circuit. |
| `VentesModule.cs`, `app.css` | Service singleton, deux styles. |
| `EnregistrementDevisDb2Tests.cs` (nouveau) | Format de PLCLE ; verrou refusé à un autre profil, réentrant, libéré (profils fictifs ZZTESTS4A/B, entrée supprimée) ; empreinte stable. Aucun test n'écrit dans les tables du devis. |

**Colonnes écrites**
- D5000F : DEPRA, DEMFG, DEMCO, DEMES, DEMRI, DEMCR, DEMFF, DEMFS, DEMFA, DEMFMA, DEPR, DEPVM, DEPVC (par unité de vente), DEPOIP.
- D60001 (éléments 1 à 30) : les données saisies et DDNTR, DDNTRG, DDNTRM, DDNML, DDPDSP.
- D60002 : boîtes ; DDRES1 à 5 pour les lignes d'une rubrique ; DDPRMA / DDPRMO pour les opérations ; DDBASE, DDRSQT, DDRSMP, DDVALO pour les lignes calculées.

**Refus d'enregistrer** : verrou détenu par un autre profil, quantité modifiée, méthode de pied non portée (B, C), aucune modification (sauf passage aux taux actuels).

**Rendu préalable (prerendering)** : la page est ouverte deux fois (rendu serveur puis circuit) ; le verrou étant réentrant pour le même profil, c'est sans effet.

**Non repris de DEV100 à l'enregistrement** : textes, livraisons, frais annexes, D60001P / D60001R / D6001C / D60003 (non modifiés par la saisie) ; DEPVR (PV remis) inchangé.

**À tester** : (1) ouvrir 15452, modifier une boîte, Enregistrer → la fiche et le Contrôle du calcul (mode Lignes) doivent montrer les nouvelles valeurs, sans écart ; (2) ouvrir le même devis avec un autre profil → « Simulation », alerte de verrou ; (3) modifier le devis dans DEV100 pendant la saisie → enregistrement refusé ; (4) quitter sans enregistrer → `SELECT * FROM NP11F.PRTLCK WHERE PLFIC = 'D5000F'` ne doit plus contenir le devis.

## 15. Lot S4b : Nouvelle version et Copier (livré, à compiler)

### 15.1 Analyse de DEV100
- **Nouvelle version** (SPCHVE, option `VE`) : n° = dernière version du devis + 1, refus si la version 9 existe ; seule l'hypothèse ouverte est reprise, elle devient l'hypothèse 1. Remis à zéro : DETAG, date du devis (aujourd'hui), PV remis (DEPVR, DEPVRM), date de prix (DEDTPA/M/J). Les livraisons sont reprises.
- **Copie** (SPCHCO + FCHCO, option `3`) : destination type, client ou prospect ; n° par `getnum(société, 'ND' | 'DT')` (AXISRV : TNUM + 1 dans AA00082) ; version 0, hypothèse 1. Effacés en plus : contact, honoraires, représentant, dossier (DEDOSP, DECLEP), monnaie, puis rechargés depuis la fiche du destinataire. **Livraisons non reprises** : reconstruites dans l'écran de livraison selon le mode du type de produit, et port recalculé par le barème (SPCLAD, non porté).
- **Devis en commande** (DETAG = '*') : DEV100 refuse la modification, la nouvelle version et l'hypothèse (sauf forçage par l'appelant) ; la copie reste possible.
- **Verrou de DEV100** : il lit D5000F en mise à jour pendant toute la saisie (verrou d'enregistrement AS400 ; « devis déjà en mise à jour » s'il est pris). Si DEV100 a le devis ouvert, notre UPDATE attend puis échoue : l'enregistrement est annulé.

### 15.2 Décisions de Julien
Copier vers le **même client** ; livraisons **comme DEV100**, donc reportées à l'onglet Livraison (S3b) : la copie est créée sans livraison et sa saisie n'est pas enregistrable d'ici là ; règle « en commande » appliquée aussi à Modifier ; après création, **ouverture de la saisie** du nouveau devis.

### 15.3 Livré
| Fichier | Rôle |
|---|---|
| `Donnees/CreationDevisDb2.cs` (nouveau) | Recopie par `INSERT … SELECT` de D5000F (en premier : réserve la clé), D50002, D50003, D50004, D50005, D50007, D50009, D60001, D60001P, D60001R, D6001C, D60003, D60002, D60004 et, pour une version, D50001. Colonnes lues dans `QSYS2.SYSCOLUMNS` (hors identité) : rien n'est perdu. Hypothèse ouverte seulement ; table sans RHYPO recopiée pour la version. Remises à zéro ci-dessus, DEPROF = profil. Copie : n° AA00082 réservé par mise à jour conditionnelle (`… AND TNUM = ?`), n° déjà présent dans D5000F sauté ; AX00F.DNBDEV + 1 pour un prospect. Transaction si les 15 tables sont journalisées (`QSYS2.OBJECT_STATISTICS`), sinon nettoyage de la nouvelle clé en cas d'échec. |
| `EnregistrementDevisDb2.cs` | `LireEtatAsync` : en commande (DETAG) et nombre de livraisons. |
| `SaisieDevisService.cs` | `CreerVersionAsync`, `CopierAsync` (contrôle d'accès, refus en commande pour la version) ; à l'ouverture : devis en commande = simulation sans verrou ; devis client sans livraison = non enregistrable. |
| `FenetreSaisie.razor` | Cartes « Nouvelle version » et « Copier » : création, notification, ouverture de la saisie ; bouton « Création… » pendant l'opération. |
| `PageSaisieDevis.razor`, `VentesModule.cs` | Message « en commande » / « sans livraison » ; service singleton. |

**Écarts restants (copie)** : représentant, monnaie, contact et règles de livraison du type de produit gardés du devis d'origine (DEV100 les reprend des fiches actuelles) ; colonnes de PV remis en euros (`F5PVRA`, `F5PVRMA` de DEV100) non remises à zéro : leur nom DB2 reste à confirmer ; pas d'appel à l'audit (`typeevt CR`) ni à DEV104.

**À tester** : (1) Saisie > Nouvelle version sur un devis non commandé → la saisie de la version suivante s'ouvre, enregistrable ; la fiche montre la nouvelle version, avec ses livraisons ; (2) même chose sur un devis en commande → refus ; Modifier → « Simulation » ; (3) Copier → nouveau n° (vérifier AA00082 'ND' incrémenté), version 0, sans livraison, saisie non enregistrable ; (4) la 10e version est refusée.

### 15.4 Correction après essai (03/11/2026) : création à l'enregistrement
Constat de Julien : « Nouvelle version » créait la version dès le Valider de la fenêtre Saisie. DEV100 n'attribue qu'un n° provisoire (SPCHVE) et n'écrit qu'à la sauvegarde (SPSOR) ; un abandon ne crée rien. Décision : **création à l'enregistrement**.
- La fenêtre Saisie ouvre la saisie **provisoire** : `…/saisie?mode=version` ou `?mode=copie` (titre « Nouvelle version 1 du devis 15452 (à créer) », « Copie du devis … (n° attribué à l'enregistrement) »). Pas de verrou PRTLCK sur le devis source (non modifié ; DEV100 le lit sans le bloquer). Version : refus en commande et au-delà de 9 dès l'ouverture.
- Bouton « Créer la version » / « Créer la copie » : `CreationDevisDb2.CreerAsync` vérifie l'empreinte du devis source, le recopie sous la nouvelle clé (n° de version recalculé, ou n° AA00082 pris à ce moment), puis applique les valeurs saisies (`EnregistrementDevisDb2.AppliquerAsync`, extrait de l'enregistrement S4a) : une seule transaction. Retour sans créer : rien n'est écrit.
- Une version ou une copie peut être créée sans modification. La copie reste sans livraison ; sa modification ultérieure attendra l'onglet Livraison.
- Fenêtre Saisie : retour aux raccourcis de la maquette (double-clic, Entrée), puisqu'elle n'écrit plus rien.

## 16. Renommage et analyse du lot S3b (03/11/2026)

**Renommage** : l'application « Consultation devis » s'appelle désormais **« Devis »** (nom du module, titre de la page de liste, README, décisions, déploiement).

### 16.1 Périmètre S3b (spécifications Devis2017 003, 004, 006, 008, 009 et DEV100)
| Onglet | Contenu | Effet sur le calcul |
|---|---|---|
| **En-tête** | désignations, catégorie, quantité, format fini (+ 3e côté, code hauteur selon le type de produit), gâche %, représentant (B000F) et commission, contact, fabricant (AI00F), norme (NOR010F), adresse d'offre (A500F), quantité juste, dossier | quantité, format, gâche, catégorie : oui ; le reste : non |
| **Livraison** | enlèvement / à livrer, port (dû, avancé, franco), transporteur (B200F), nombre de lieux, fractions, espacement, facturation (D5000F) ; **lignes de livraison D50001** reconstruites selon le mode (SPCHAL : adresses du client, adresse par défaut, routeur) | **port V(29)** : recalculé par SPCLAD / SPCPOR (barème transporteurs B300F / B400F, moins cher si transporteur non imposé) |
| **Hypothèses** | création d'hypothèses de quantité (1 à 9, max + 1), automatique (jusqu'à 5 quantités) ou manuelle | nouvelle quantité : recalcul complet |
| **Récap** | prix remis (unité de vente, prix unitaire ↔ prix total DEPVR, date DEDTPA/M/J) ; pied déjà calculé | non (prix remis) |

### 16.2 Point important trouvé dans DEV100 (concerne aussi S4a)
Dans le pied (FPIED), DEV100 **recalcule le port** des livraisons (SPCLAD) quand le livraison est « à livrer » (DECLAL = 'A') et que le **poids à transporter** (R(5), arrondi au kg) a changé, ce qui arrive dès qu'une quantité, des poses, un format ou le papier changent. En port franco, le montant de port (D50001.DEMTP1) entre dans le PRA. Le prototype garde aujourd'hui le port enregistré : après une modification qui change le poids, son PRA peut différer de celui que DEV100 aurait calculé.

### 16.3 Proposition de découpage
1. **S3b-1 Livraison et port** : onglet Livraison, lignes D50001 (SPCHAL), port SPCLAD / SPCPOR (~300 lignes RPG) ; débloque la modification de la quantité, l'enregistrement des copies et corrige le point 16.2.
2. **S3b-2 En-tête** : champs et recherches ; quantité et format avec recalcul et livraisons.
3. **S3b-3 Récap et hypothèses** : prix remis ; hypothèses (même mécanisme que la nouvelle version).

### 16.4 Décisions de Julien et lot S3b-1a livré : recalcul du port (à compiler)
Réponses : **Livraison et port d'abord** ; d'ici là, **recalculer le port comme DEV100** (pas de blocage).

**Port de DEV100** (`Moteur/CalculPort.cs`) :
- **SPCLAD** : seulement pour un devis « à livrer » (DECLAL = 'A'), sinon V(29) = 0. Recalcul si le poids à transporter arrondi au kg diffère de DEPOIP enregistré (E2PDSP), sinon montants, transporteur et poids enregistrés gardés. Si le devis n'impose pas de transporteur (DETRS = 0), chaque livraison repart à la recherche du moins cher. Port **franco** seulement : en port dû ou avancé, montants à 0. Livraisons à quantité 0 ignorées.
- **SPCPOR** : poids livré = R × quantité livrée / quantité devisée (/ fractions), au moins 1 kg ; tranche B300F (première ≥ poids) ; transporteur imposé (B400F) ou le moins cher (B400L1 actifs) ; option « payant pour » (AA0007.SOP12) : prix au poids de fin de tranche dans la tranche suivante, puis prix pour 3 tonnes ; transporteur actif (B200L1) sinon port 0 (anomalie 622) ; montant = poids / unité (K, C, T, F) × prix, + frais fixes MFRIMB, × fractions ; mille plus.
- **SPRCTR** : prix du barème 1, 2 ou 3 de la livraison, le moins cher gardé.
- Poids : R(5) = Σ poids papier sans gâche (R(2)) ; méthode de poids 1 (AA000Y.PGPRTR, 6e car.) : R(6) = Σ poids format ouvert, majoré du % des 7e-8e car.

**Intégration** :
- Référentiel : tranches, barèmes, transporteurs actifs, SOP12, PGPRTR (`ReferentielDevisDb2.ChargerPort`).
- Chargement : livraisons D50001 avec leur n° d'enregistrement relatif (`RRN`), la clé (… + DEPRIO) n'étant pas unique.
- `CalculDevis` : port recalculé dans le PRA ; DEPOIP = R(5) (comme E2PDSP de DEV100).
- Enregistrement : DETRSA, DEUNPX, DEMTP1, DEMTPM, DEPDSL, DEPDPP réécrits par `RRN` ; empreinte élargie à D50001. Nouvelle version : livraisons recopiées une par une avec le port recalculé. Copie : pas de livraison, donc pas de port.
- Page de saisie : tableau « Livraisons et port » (recalculé ou enregistré, poids à transporter).
- Test `CalculPortDb2Tests` : port recalculé de force sur 20 devis récents franco, comparé à DEMTP1 (rapport `golden-master-Port.txt`). Un barème modifié depuis le devis donne un écart légitime.

**Suite (S3b-1b)** : onglet Livraison (zones de livraison, lignes D50001 selon le mode, SPCHAL), modification de la quantité du devis.

### 16.5 Mesure du port (03/11/2026)
`CalculPortDb2Tests` : **20 livraisons sur 20 identiques à DEV100** (transporteur, poids livré, unité, port, mille plus), unités C et F, de 10 kg à 16,8 t. Les 20 cas ont un transporteur imposé : la recherche du moins cher et le « payant pour » ne sont couverts que par les tests unitaires `CalculPortTests` (barèmes fictifs, résultats calculés d'après le RPG).

### 16.6 Lot S3b-1b livré : onglet Livraison (à compiler)
**Analyse DEV100** (écrans DEV10002 et DEV10003, SPCTL3, SPSOR) :
- DEFAC est le **type d'adresse de livraison** (F facturation, L livraison, R routeur, C combiné), et non une destination de facturation comme l'indiquait la spécification Devis2017 004 ; DEFATL : facture totale (1), à chaque livraison (2), multi-échéance (3).
- Contrôles de l'écran 2 (devis « à livrer ») : port D/A/F (552), transporteur actif (1032), nombre de lieux (553), type d'adresse (575), routeur seulement si le client a un code routeur (62), fractions (556), espacement selon fractions et production stockée (603), facturation (574) ; plusieurs lieux avec « F » deviennent « C » ; enlèvement (E) : port, transporteur, lieux et type d'adresse effacés.
- Contrôles des livraisons (lignes non vides avec quantité) : barème 1 à 3 (1077), département de la table DP (1276), nombre d'adresses = nombre de lieux (573), somme des quantités = quantité du devis (572).
- Quantité du devis modifiée avec une adresse de facturation ou routeur : la première livraison suit (4082).
- Enregistrement (SPSOR) : seules les livraisons d'un devis « à livrer » avec quantité, département et barème sont réécrites ; les autres lignes sont supprimées.

**Livré** :
- `Moteur/LivraisonDevis.cs` ; chargement complet des livraisons et du code routeur du client ; référentiel : transporteurs actifs (noms) et départements (AA00083 « DP »).
- Session : livraisons modifiables (ajout, suppression), conditions de livraison, contrôles ci-dessus (raison de non-enregistrement), SMODIF du port (quantité, type d'adresse, lieux, fractions, critères d'une livraison), annulation.
- Enregistrement : DEQTED et conditions de livraison (DECLAL, DEPORT, DETRS, DELIEU, DEFAC, DEFRAC, DEMOIS, DEFATL) ; D50001 : suppression, mise à jour et ajout par n° relatif. Nouvelle version : lignes gardées recopiées (colonnes de décomposition comprises) avec les zones saisies, lignes ajoutées insérées. **Copie : livraisons saisies dans l'onglet, la copie devient enregistrable.**
- **La quantité du devis est désormais modifiable et enregistrable** (si les livraisons sont cohérentes).
- Page : onglet **Livraison** (conditions, tableau des livraisons éditable avec poids et port recalculés, erreurs) ; tests `CalculPortTests`.

**Reste (S3b-1c)** : rechargement des adresses depuis la fiche client selon le type d'adresse (SPCHAL : adresse par défaut, routeur, adresses de livraison, combiné) ; recherche dans le carnet d'adresses (A500F).

### 16.7 Essais S3b-1b (03/11/2026)
- Compilation : trois corrections Razor dans la page (nom de variable en double, guillemets doubles dans un attribut, boucles sur une ligne avec déconstruction).
- Départements : DEV100 contrôle la zone dans AA0008L1, fichier logique sur **AA00080 à AA00083** (lignes actives, TTAG à blanc) ; le prototype ne lisait que AA00083, d'où « département 45 inconnu ». Corrigé.
- **Essais de Julien concluants** : onglet Livraison, contrôles, quantité, enregistrement.

### 16.8 Lot S3b-1c livré : adresses de livraison du client (à compiler)
**Analyse DEV100** :
- **SPCHAL** (chargement des adresses) : L (au moins 1 lieu) : carnet d'adresses actif du client (A500L1), quantités à saisir ; R : adresse du routeur (PRT090L1, barème 1 par défaut) si le client a un code routeur, pour la quantité du devis ; F : adresse par défaut du carnet (AA0003.CDNAL) pour la quantité du devis ; C : adresse de facturation, routeur puis carnet, quantités à saisir ; sinon : adresse de facturation (barème CODBAR ou 1, département CDEPT ou début du code postal) pour la quantité du devis ; prospect : son adresse (AX00F) s'il n'y a qu'un lieu. Appelé à la création, à la copie, et quand le type d'adresse change.
- **Lecture d'un devis** : une livraison enregistrée sans adresse est complétée depuis le carnet (n° DEPRIO) ou, sans n°, depuis l'adresse de facturation du client.
- **SPSOR** : une adresse identique à celle du carnet n'est pas écrite (seul son n° est gardé) ; identique à l'adresse de facturation, ni l'adresse ni le département ne sont écrits. C'est pourquoi les devis 14730 et 15415 avaient une livraison sans département.
- DEPRIO (3 chiffres) recouvre ALNLIG (4 chiffres) : un n° d'adresse ≥ 1000 n'est pas retrouvé par DEV100 (comportement reproduit).

**Livré** : `Moteur/AdressesLivraison.cs` (SPCHAL, complément, réduction) ; chargement des adresses du client avec le devis ; complément des livraisons à la lecture, réduction à l'enregistrement ; rechargement automatique au changement du type d'adresse et à l'ouverture d'une copie ; bouton « Recharger les adresses du client » ; tests `AdressesLivraisonTests`.
