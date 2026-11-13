# DOSMAQ — Maquettes (envois et retours) d'un dossier de fabrication

> *Source :* `DOSMAQ.rpgle` (954 l.), DSPF `DOSMAQFM` (162 l.) — *Type :* RPG III/IV colonne (pas de SQL), `/COPY HBP2CVTR`
> *Date d'analyse :* 2026-11-13 — *Module :* ordres / dossiers de fabrication (chapitre de DOS510, liste DOS005)
> *Titre dans le source :* « Mise à jour des Dossiers : Gestion des Marqueurs MAQ » ; écran : « Gestions des Maquettes ».
> Une variante `DOSMAQYB` existe (cartographie `programmes_fichiers.csv`) ; elle n'a pas été lue.

## Synopsis

DOSMAQ tient le **suivi des maquettes envoyées au client** pour un dossier de fabrication : jusqu'à 5 lignes (en pratique), chacune avec une date d'envoi, une date de retour, une date de relance ou un nombre de jours de relance, et une observation. Les lignes sont stockées dans **ABMAQ** (même structure de zones que AB009, préfixe `F9`).

À la validation (F9), le programme **supprime puis réécrit** toutes les lignes ABMAQ du dossier. Pour chaque envoi nouvellement saisi, il crée l'événement **EEPR** et, pour chaque retour nouvellement saisi, l'événement **RMAQ**, par **TRTMSG** (écriture AB0019 + mail). Il écrit aussi des marqueurs Direct Planning **`MAQ`** dans **DIR100** et l'historique **DOS040** (type `BT`).

Usage réel faible : ABMAQ compte **25 lignes** dans NP11F, dernière modification le 2026-10-06 (`carto_tables.csv`).

## Appelants et contexte d'appel

| Appelant | Contexte | Lignes |
|---|---|---|
| **DOS510** (dossier de fabrication) | Chapitre de la liste des programmes du dossier (table DOS005, appel dynamique : le nom DOSMAQ n'apparaît pas en dur dans DOS510). DOS510CLP cite un recouvrement d'impression `DOSMAQU`. | DOS510CLP l. 544 |

La recherche de `DOSMAQ` dans `x:\NP11SRC\temp` ne trouve en dur que TRTMSG (branche `JOB = 'DOSMAQ'`, l. 755) et DOS510CLP. Utilisateurs d'ABMAQ (cartographie) : DOSMAQ, DOSMAQYB (écriture), DOS300CLP / DOS305 (épuration), DOS500 (lecture, marqueur MAQ).

**Paramètres** (`*ENTRY`, l. 336-338) :
- `PAR1` (256 c.) : société `PSOC` (1-4), `JOB` (201-210, forcé à `DOSMAQ`), `PINAT` (initiales, relues dans AI00F), `TYPGM` forcé à `E` ;
- `PAR2` (256 c.) : société, dossier `PDOSS` (5-9), clé `PCLEF` (10), retour `PRET` (11), `TOPVISU` (13 : `O` = consultation seule).
- **Retours :** `PRET = '2'` sur F12 (l. 406) ; `PRET = '3'` si le dossier n'a pas de maquette (`CCMAQ = 'N'`, l. 486-490) ; `PRET = '4'` après impression réussie (code mort, R9).

## Écrans et enchaînement

| Format | Rôle |
|---|---|
| `DOSMAQC1` / `DOSMAQ01` | Sous-fichier de 5 lignes (`SFLSIZ = SFLPAG = 5`). En-tête : société, client, dossier et clé, désignations `CCDES1`/`CCDES2`, modèle `CCMODL`/`CCINDC`. Colonnes : n° (`ENBR`, 1 chiffre), date d'envoi, date de retour, date de relance, nombre de jours, observation (30 c.). Zones cachées `TAGPR` (ligne close : envoi + retour) et `TAGENV` (envoi sans retour au chargement). |
| `DOSMAQ41` | Pied : F1 Aide, F9 Validation, F12 Retour (F9 masqué en consultation ou si l'indicateur 20 est allumé). |

```mermaid
flowchart TD
    A([DOS510 chapitre DOS005]) --> E[AA0007 société / AI00F initiales]
    E --> L[AB001 dossier]
    L -->|introuvable ou CCTAGS non blanc| Z([Fin silencieuse])
    L -->|CCMAQ = N| Z3([Fin, PRET=3])
    L --> C[Chargement ABMAQ + lignes vierges jusqu'à 5]
    C --> S[DOSMAQC1 — Maquettes]
    S -->|Entrée| CTL[SPCTL contrôles] --> S
    S -->|F9| CTL2[SPCTL] -->|erreur| S
    CTL2 --> W[SPSOR : DELETE ABMAQ + WRITE + TRTMSG EEPR/RMAQ + DIR100 MAQ + DOS040 BT] --> F([Fin])
    S -->|F12| F2([Fin, PRET=2])
    S -->|F1| AID[PRTAID] --> S
```

## Règles métier

- **R1. Accès.** La société doit exister dans AA0007, sinon fin immédiate *(SPENV l. 895-902)*. Le dossier doit exister dans AB001 et **ne pas être soldé** (`CCTAGS` blanc), sinon fin sans message *(l. 471-475, 496-498)*.
- **R2. Dossier sans maquette.** Si `AB001.CCMAQ = 'N'`, le programme se termine avec `PRET = '3'` sans afficher l'écran *(l. 486-490)*. Le choix « maquette O/N » se fait donc dans l'en-tête du dossier (DOS500).
- **R3. Consultation seule.** `TOPVISU = 'O'` (indicateur 25) protège toutes les zones et masque F9 *(l. 368 ; DDS l. 42-74, 155)*.
- **R4. Chargement.** Les lignes ABMAQ du dossier sont lues dans l'ordre de la clé. Les années 4 chiffres (`F9DTEA`, `F9DTRA`, `F9DTLA`) sont réduites à 2 chiffres pour l'écran. Le n° affiché `ENBR` est le **rang** dans le sous-fichier, pas `F9LIG` *(l. 501-530)*.
- **R5. Ligne close.** Une ligne avec date d'envoi **et** date de retour est marquée `TAGPR = '*'` et **protégée** (indicateur 20) : on ne peut plus la modifier *(l. 514-518 ; DDS l. 43-44)*. Une ligne avec envoi sans retour est marquée `TAGENV = '*'` (sert à ne pas recréer l'événement d'envoi, R7) *(l. 519-522)*.
- **R6. Lignes vierges.** Le sous-fichier est complété par des lignes vierges **jusqu'à 5 lignes** ; s'il y a déjà 5 lignes ou plus, aucune ligne vierge n'est ajoutée *(l. 532-546)*. Le défilement (ROLLUP, ind. 70) n'est pas traité.
- **R7. Chronologie des maquettes.** On ne peut saisir une date d'envoi sur une ligne que si la ligne précédente a une date d'envoi (tableau `CTR`, ind. 62) *(l. 559-568, 621-626)*.
- **R8. Validation (F9).** Après les contrôles (ind. 60 à 69), `SPSOR` *(l. 653-856)* :
  1. **supprime toutes les lignes ABMAQ du dossier** *(l. 655-660)* ;
  2. réécrit chaque ligne qui a une date d'envoi : dates converties en `AAAA` par la routine `HBà24Y` (copie HBP2CVTR), `F9LIG = ENBR` (rang), observation et jours repris *(l. 664-695)* ;
  3. **envoi nouveau** (envoi saisi, pas de retour, `TAGENV` blanc) : appel **TRTMSG** avec l'événement **`EEPR`** (envoi d'épreuve) à la date d'envoi et l'observation en texte *(l. 699-738)* ;
  4. **toute ligne avec envoi sans retour** (sans condition sur `TAGENV`) : écriture **DIR100** marqueur `MAQ`, statut **`3`**, date 1 = date d'envoi (siècle forcé à 20), commentaire « N° *rang* *observation* », date et heure système *(l. 740-755)* ;
  5. **retour nouveau** (envoi et retour, `TAGPR` différent de `*`) : **TRTMSG** événement **`RMAQ`** à la date de retour, puis **DIR100** `MAQ` statut **`4`**, dates 1 = envoi et 2 = retour *(l. 759-813)* ;
  6. **historique DOS040** (`HITYPM = 'BT'`, clé, client, initiales, date et heure) si la date du dossier (`CCDATA/M/J`) est **antérieure au jour** *(l. 845-854)*.
- **R9. Impression (code mort).** Un appel à `PRTBCH00` (édition `SCS`, `*STD`, `C7TYPR = 'I'`) est prévu si l'indicateur 32 est allumé, mais 32 n'est jamais allumé (seulement éteint l. 662) *(l. 819-842)*.
- **R10. Événements et mails (TRTMSG, branche `DOSMAQ`).** TRTMSG *(TRTMSG l. 755-798, 2118-2286)* :
  - écrit un événement de dossier **AB0019** (`FATE` = EEPR ou RMAQ, date du jour, n° de ligne suivant, profil, `FAPGM = 'O'`), avec le texte « Tracé *article* envoyé le jj/mm/aa » ou « Tracé *article* retourné le jj/mm/aa » et l'observation en 2e texte ;
  - lit le paramétrage du type d'événement dans **DOS030** : envoi au fabricant (`TEEMFA`), au représentant (`TEEMRP`, via B000F puis AI00F), à 5 profils (`TEPRF1`-`5`) ;
  - envoie un **mail** à ces destinataires par `SBMJOB SNDEMAIL` (commande soumise via QCMDEXC, sujet « Dossier n/clé : désignation (client) »).

## Contrôles et validations

| Écran | Champ | Contrôle | Ind. / message | Lignes |
|---|---|---|---|---|
| DOSMAQ01 | Date d'envoi | Valide (PRTDAT) | 60 DAT0001 | 570-577 |
| DOSMAQ01 | Date de retour | Valide | 61 DAT0001 | 581-586 |
| DOSMAQ01 | Date de retour | Exige une date d'envoi | 62 GEN0001 | 587 |
| DOSMAQ01 | Date de retour | ≥ date d'envoi (PRTDAT `CRET = '3'`) | 63 DAT0004 | 588-592 |
| DOSMAQ01 | Retour, relance, jours ou observation | Exigent une date d'envoi | 62 GEN0001 | 595-600 |
| DOSMAQ01 | Date de relance | Valide | 64 DAT0001 | 602-608 |
| DOSMAQ01 | Date de relance | ≥ date d'envoi | 65 DAT0004 | 609-614 |
| DOSMAQ01 | Relance / jours | Date de relance et nombre de jours exclusifs | 66 GEN0012 | 617-619 |
| DOSMAQ01 | Date d'envoi | La ligne précédente doit avoir un envoi | 62 GEN0001 | 559-568 |

Le message `GEN0061` (ind. 67) est déclaré dans le DDS mais jamais allumé. Les textes des messages PRTMSG ne figurent pas dans les sources lues.

## Tables

| Table | Accès | Usage |
|---|---|---|
| AA0007 | Lecture | Société (raison sociale) |
| AI00F | Lecture | Initiales de l'utilisateur (`ACINI`) |
| AB001 | Lecture | Dossier : client, désignations, modèle, `CCMAQ`, `CCTAGS`, date du dossier |
| AA0003 | Lecture | Nom du client |
| **ABMAQ** | **Lecture, suppression, écriture** | Lignes de maquette du dossier (réécriture complète à F9) |
| **DIR100** | **Écriture** | Marqueur `MAQ` statut 3 (envoyée) ou 4 (retournée) |
| **DOS040** | **Écriture** | Historique de modification du dossier, type `BT` |

Écritures indirectes par **TRTMSG** : **AB0019** (événements de dossier). TRTMSG lit aussi AB001, AA0003, DOS030, BOX010, B000F, AI00F.

## Appels IBM i

| Programme | Rôle (à réécrire en natif) | Lignes |
|---|---|---|
| PRTRTVUS | Profil utilisateur courant (→ session du prototype) | 347 |
| PRTAID | Aide en ligne (F1) | 413 |
| PRTDAT | Contrôle d'une date (`CRET = '1'` invalide) ou d'un intervalle de deux dates (`CRET = '3'` fin < début) | 863 |
| FCEDTANY | Mise en forme d'une date en texte ; le résultat (`EnvDtAlpha`, `EetDtAlpha`) n'est plus utilisé depuis la mise en commentaire de l'écriture AB0019 directe | 709, 768 |
| **TRTMSG** | Écrit l'événement AB0019 (EEPR / RMAQ) et envoie un mail (SNDEMAIL soumis) aux destinataires paramétrés dans DOS030 : fabricant du dossier, représentant, jusqu'à 5 profils. Le prototype doit faire les deux : écriture de l'événement et envoi du mail (service natif) | 886 |
| HBà24Y (copie HBP2CVTR) | Conversion d'année 2 → 4 chiffres | 670, 675, 683 |
| PRTBCH00 | Édition différée (jamais appelée, R9) | 830 |

## Anomalies relevées

1. **Réécriture non transactionnelle** d'ABMAQ : suppression de toutes les lignes puis réécriture sans contrôle de validation *(l. 655-695)*.
2. **Marqueur DIR100 `MAQ` statut 3 réécrit à chaque validation** pour toute ligne envoyée sans retour, même inchangée (pas de test sur `TAGENV`, contrairement à l'événement EEPR) *(l. 740-755)*. Même défaut que DIR100 dans DOS500 (R39).
3. **Contrôle de chronologie sur le mauvais rang.** La boucle de contrôle parcourt les lignes par `W`, mais le test « ligne précédente envoyée » et le marquage `CTR(T)` utilisent `RANG` (rang du dernier enregistrement), pas `W`. En cas d'erreur, le `CHAIN VAR` relit la ligne précédente dans le même format, et c'est elle qui est réaffichée (`UPDATE`) *(l. 559-565, 621-626, 647)*.
4. **Débordement au-delà de 5 lignes.** `CTR` a 5 postes, `T` et `ENBR` ont 1 chiffre : un dossier avec plus de 5 (ou 9) maquettes provoque une erreur d'indice (`*PSSR` → DUMP). Au-delà de 5 lignes, plus aucune ligne vierge n'est proposée et ROLLUP n'est pas géré : on ne peut pas ajouter une 6ᵉ maquette *(l. 527, 532-546, 621-623 ; DDS l. 40, 81-82, 87)*.
5. **Indicateur 20 partagé** entre les lignes et le pied : F9 est masqué si la dernière ligne traitée est close *(DDS l. 85, 155-159)*.
6. **Siècle codé en dur** : `movel 20` sur l'année des dates DIR100 *(l. 749, 801, 805)*.
7. **Texte d'événement trompeur** : TRTMSG écrit « Tracé *article* envoyé / retourné », alors que DOSMAQ ne transmet pas d'article (`PART13` vidé) et traite des maquettes ; il relit BOX010 avec cet article vide *(TRTMSG l. 759, 771, 781 ; DOSMAQ l. 718)*.
8. **Code mort** : impression PRTBCH00 (ind. 32 jamais allumé), écriture AB0019 directe en commentaire, FCEDTANY inutile, message GEN0061, champs `PCPGEN`, `RETLST` *(l. 711-733, 770-792, 819-842)*.
9. **Mail par commande concaténée** : TRTMSG construit `SBMJOB SNDEMAIL` en concaténant sujet, texte et adresses (apostrophes remplacées par des guillemets) et l'exécute par QCMDEXC *(TRTMSG l. 2259-2284)*.

## Questions

1. Le suivi des maquettes est-il encore utilisé ? ABMAQ ne compte que 25 lignes ; quelles sociétés s'en servent ? Les validations client passent-elles désormais par CloudFlow, comme le BAG ?
2. Faut-il reprendre l'événement EEPR/RMAQ et le **mail** (destinataires DOS030), ou seulement l'historique des envois et retours ?
3. Les marqueurs DIR100 `MAQ` (Direct Planning) sont-ils encore lus (projet WinDev GammeDP2, navigateur logistique) ?
4. Que fait la variante `DOSMAQYB`, et laquelle est en production ?
5. Faut-il lever la limite pratique de 5 maquettes par dossier ?
