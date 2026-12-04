-- =====================================================================
-- Journalisation des tables écrites par la sortie automatique des caisses (module Sorties de fabrication, lot SF3), pour les
-- écrire dans une transaction : réservations AJ001 / AJ002, lignes de PRA A20002. A700F l'est déjà.
-- Tables existantes : seule leur journalisation change (aucune donnée ni structure modifiée).
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/AJ001) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/AJ002) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/A20002) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
