-- =====================================================================
-- Journalisation des tables des réservations de stock et de la répartition (module Production, lot P6), pour les écrire
-- dans les transactions : réservations AJ001 (en-têtes) et AJ002 (lignes), études ETU010E (rattachement d'une étude à la
-- répartition DOSREP), process de répartition ABPRC.
-- Tables existantes : seule leur journalisation change (aucune donnée ni structure modifiée). Le RPG et le WinDev n'en sont pas
-- affectés (ils n'ouvrent pas ces tables sous contrôle de validation).
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Appliqué sur NP11F de test le 14/11 (David : journaliser sans redemander). Une table déjà journalisée renvoie CPF7030 : sans
-- conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/AJ001) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/AJ002) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/ETU010E) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/ABPRC) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
