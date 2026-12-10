-- =====================================================================
-- Journalisation de PROD_COLISAGE (cartons des OPR), écrite en transaction par la tablette StocksArticles (lot SA5,
-- conditionnement : nouveau carton, clôture, réouverture, suppression). Table existante : seule sa journalisation change
-- (aucune donnée ni structure modifiée) ; les PHP des terminaux n'en sont pas affectés.
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/PROD_COLISAGE) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
