-- =====================================================================
-- Tablette « Produits finis » (module Atelier, lot T4, 07/12/2026) : code mouvement de la réception Kimmel, repris du
-- custom.ini de l'installation PHP (mouvementTransfertLog = TK). Sans ce script, la tablette prend TK.
-- Les dépôts de réception payé / non payé (DEPOTRECEPP / DEPOTRECEPNP, script 20261207-1200) doivent être saisis pour la
-- société : la réception les exige.
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('ATELIER', 'MVTTRANSFERTLOG', 'Code mouvement des réceptions Kimmel (tablette)', 'C', 'TK', 'S', 190);
