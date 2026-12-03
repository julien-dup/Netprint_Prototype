-- =====================================================================
-- Journalisation des tables écrites par la saisie des sorties de fabrication (module Sorties de fabrication, lot SF1), pour les
-- écrire dans une transaction : sorties DOS010, lots AL00F, articles SPF010 (dernière fabrication, emballage par), articles à
-- fabriquer AB0020, synchronisation de la sous-traitance SYN100. A700F et AB001 le sont déjà (BL, OPR).
-- Tables existantes : seule leur journalisation change (aucune donnée ni structure modifiée). DOS600 et le WinDev n'en sont pas
-- affectés (ils n'ouvrent pas ces tables sous contrôle de validation).
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/DOS010) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/AL00F) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/SPF010) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/AB0020) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/SYN100) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
