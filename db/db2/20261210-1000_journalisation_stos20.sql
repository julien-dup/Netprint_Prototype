-- =====================================================================
-- Journalisation de STOS20 (pointages des inventaires SSCC), écrite en transaction par la tablette StocksArticles (lot SA6,
-- inventaire SSCC). Table existante : seule sa journalisation change (aucune donnée ni structure modifiée) ; les PHP des
-- terminaux n'en sont pas affectés.
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/STOS20) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
