-- =====================================================================
-- Journalisation des tables écrites par la modification SSCC (module Sorties de fabrication, lot SF5), pour les écrire dans
-- une transaction : transferts d'emplacement A900F. PROD_ENTITE l'est déjà (écrite en transaction par les BL).
-- A700F, DOS010, AB0020 et AB001 le sont déjà (lots précédents).
-- Tables existantes : seule leur journalisation change (aucune donnée ni structure modifiée).
-- Application : une fois, par son auteur, sur chaque bibliothèque visée (remplacer NP11F, et NP11JRN/JRN par son journal).
-- Une table déjà journalisée renvoie CPF7030 : sans conséquence.
-- =====================================================================

CALL QSYS2.QCMDEXC('STRJRNPF FILE(NP11F/A900F) JRN(NP11JRN/JRN) IMAGES(*BOTH)');
