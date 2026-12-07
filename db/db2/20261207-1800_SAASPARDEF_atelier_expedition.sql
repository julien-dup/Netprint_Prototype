-- =====================================================================
-- Tablette « Produits finis » (module Atelier, lot T6, 07/12/2026) : code des transferts d'emplacement vers le pré-BL et au
-- chargement (A900F), repris du custom.ini de l'installation PHP (mouvementPrepa = TP). Sans ce script, la tablette prend TP.
-- Les emplacements du pré-BL (EMPLPREBL) et de prépa (EMPLPREPA), script 20261207-1200, doivent être saisis pour la société
-- (valeurs PPG du custom.ini : DESTOCK et PREPA) : la prépa, le picking et le chargement les exigent.
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- EXP509 et EXP517 doivent être journalisés (écrits en transaction) : ils le sont pour la saisie des BL du module Logistique.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('ATELIER', 'MVTPREPA', 'Code des transferts d''emplacement vers le pré-BL (tablette)', 'C', 'TP', 'S', 200);
