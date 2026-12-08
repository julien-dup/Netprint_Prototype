-- =====================================================================
-- Tablette « Produits finis » (module Atelier, lot T3, 07/12/2026) : codes mouvement de stock écrits par la tablette, repris
-- du custom.ini de l'installation PHP (mouvementTransfert = TD, mouvementEntreeSimple = ES).
-- Niveau société (PANIV = 'S') ; valeur par défaut celle du custom.ini. Sans ce script, la tablette prend TD et ES.
-- Utilisé par NetPrint.Modules.Atelier.ProduitsFinis (Services/AtelierService : transferts de dépôt, entrée simple).
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('ATELIER', 'MVTTRANSFERT',    'Code mouvement des transferts de dépôt (tablette)', 'C', 'TD', 'S', 170),
    ('ATELIER', 'MVTENTREESIMPLE', 'Code mouvement des entrées simples (tablette)',     'C', 'ES', 'S', 180);
