-- =====================================================================
-- Tablette d'atelier (lot S0, 08/12/2026) : versions de tablette SSCC de chaque société (conception
-- docs/atelier/conception-tablettes-sscc.md § 6.4). Codes séparés par des virgules : PPG, GRAPHIDECOR, CFP, STOCKSARTICLES,
-- PET, PALETTE. Sans valeur, la connexion de la tablette est refusée (pas de version par défaut : une société ne doit jamais
-- voir les fonctions d'une autre). Plusieurs versions : écran de choix de l'application après la connexion.
-- Niveau société (PANIV = 'S') : la valeur de chaque société est à saisir dans SAASPARVAL, PAUSER à blanc :
--   INSERT INTO NP11F.SAASPARVAL (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD) VALUES
--     (8, 'ATELIER', 'VERSIONS', ' ', 'PPG', CURRENT TIMESTAMP, 'JDC');
-- (société 8 : 'PPG,STOCKSARTICLES' quand StocksArticles sera livrée ; 29 GRAPHIDECOR, 20 CFP, 31 PET, 1 PALETTE, chacune
-- posée par le lot qui livre la version).
-- Utilisé par NetPrint.Modules.Atelier (Services/ParametresTablette, ComptesAtelier, VersionCourante).
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('ATELIER', 'VERSIONS', 'Versions de la tablette (codes séparés par des virgules)', 'C', '', 'S', 5);
