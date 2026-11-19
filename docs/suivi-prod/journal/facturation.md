# Journal — Facturation

_Page générée par `outils/journal.py` à partir de l'historique Git : ne pas la modifier à la main. Les fusions sont rangées d'après le nom de leur branche ; tout ce qui n'est pas rangé est dans « Commun »._

## Branches en cours (pas encore fusionnées)

Aucune.

## Semaine du 09/11 au 15/11/2026

- **2026-11-13** · #54 `facturation/entree-unique` — Julien
    - Facturation : une seule entrée, onglets Factures / Facturation automatique / Envoi / Comptabilisation

## Semaine du 02/11 au 08/11/2026

- **2026-11-05** · #9 `facturation/comptabilisation` — David
    - Facturation : décisions de David sur la comptabilisation (TVA, escompte, inter-sociétés, regénération, Sage)
    - Facturation : calcul des écritures comptables d'une facture (F7, reprise de FAC212), sans écriture
    - Facturation : corrections de relecture du calcul des écritures (compte à 0, montants négatifs, lectures)
    - Facturation : écritures comparées aussi à la comptabilité de la société 31 (ANA11FPET, 17 factures sur 17)
    - Facturation : journal partiel des ventes et écran de préparation de la comptabilisation (F7, FAC210 / FAC211P2)
    - Facturation : corrections de relecture du journal partiel (comptes des seules factures comptabilisables, société comptable)
    - Facturation : journal comparé à la comptabilité (société 8 : journal 11 corrigé dans FAC010)
    - Facturation : décision sur le journal des ventes dans la fiche, fins de ligne du test
    - Facturation : comptabilisation des factures dans le sas de la comptabilité (ANA230) et marque FDCOMP en une transaction (F7, FAC212 / FAC21C)
    - Facturation : regénération d'un lot d'écritures et factures déjà en comptabilité écartées (F7)
    - Facturation : fichier d'import Sage Ligne 100 de la société 55 à la comptabilisation (F7, FAC216, PTYPEC 10)
    - Facturation : factures inter-sociétés par fichiers à la comptabilisation (F7, FAC450 / FAC450CLP)
    - Facturation : CSV inter-sociétés identique au fichier réel de FAC450 (largeur fixe, RWS AC)
    - Facturation : fiche de comptabilisation, format du CSV inter-sociétés vérifié sur un fichier réel
    - Facturation : comptabilisation comparée à la copie de production de GOUZY (société 9)
    - Facturation : comptabilisation comparée à la production de SMIC (société 11)
