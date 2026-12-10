-- =====================================================================
-- Tablette d'atelier, StocksArticles (lot SA6, 10/12/2026) : codes mouvement A700F de la sortie destruction (fonction 12,
-- genereSortie ; custom.ini mouvementSortieSimple, mouvementDestruction).
-- Niveau société (PANIV = 'S'). Valeur de PRINTOR (société 8) à saisir dans SAASPARVAL (destruction : SD chez PRINTOR, DU
-- chez PETREL) :
--   INSERT INTO NP11F.SAASPARVAL (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD) VALUES
--     (8, 'ATELIER', 'MVTDESTRUCTION', ' ', 'SD', CURRENT TIMESTAMP, 'JDC');
-- Utilisé par NetPrint.Modules.Atelier.StocksArticles (Services/ParametresStocks).
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('ATELIER', 'MVTSORTIESIMPLE', 'Code mouvement des sorties simples (tablette)', 'C', 'SS', 'S', 350),
    ('ATELIER', 'MVTDESTRUCTION',  'Code mouvement des destructions (tablette)',    'C', 'DU', 'S', 360);
