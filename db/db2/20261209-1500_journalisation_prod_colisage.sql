-- =====================================================================
-- Journalisation de PROD_COLISAGE (cartons des OPR), écrite en transaction par la tablette StocksArticles (lot SA5,
-- conditionnement : nouveau carton, clôture, réouverture, suppression). Table existante : seule sa journalisation change
-- (aucune donnée ni structure modifiée) ; les PHP des terminaux n'en sont pas affectés.
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

-- PROD_COLISAGE est un nom SQL long : STRJRNPF demande le nom système de la table (10 caractères), lu dans SYSTABLES
-- (correction du 10/12 : le nom long donnait CPF0006).
BEGIN
    DECLARE NOM_SYSTEME VARCHAR(10);
    SELECT SYSTEM_TABLE_NAME INTO NOM_SYSTEME FROM QSYS2.SYSTABLES
        WHERE TABLE_SCHEMA = 'NP11F' AND TABLE_NAME = 'PROD_COLISAGE';
    CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/' CONCAT NOM_SYSTEME CONCAT ') JRN(NP11JRN/JRN) IMAGES(*BOTH)');
END;
