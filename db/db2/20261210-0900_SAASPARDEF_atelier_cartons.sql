-- =====================================================================
-- Tablette d'atelier, StocksArticles (lot SA5, 10/12/2026) : étiquettes des cartons (fonction 7, Conditionner). Le PDF de
-- l'étiquette carton et celui de l'étiquette de contenu sont déposés dans un dossier de l'IFS (QSYS2.IFS_WRITE_BINARY par la
-- connexion DB2), d'où ils sont imprimés (comme le PHP : custom.ini cheminPDFCarton, etiquetteCartonLargeur / Hauteur,
-- nomSociete, villeSociete).
-- Niveau société (PANIV = 'S'). Valeurs de PRINTOR (société 8) à saisir dans SAASPARVAL :
--   INSERT INTO NP11F.SAASPARVAL (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD) VALUES
--     (8, 'ATELIER', 'ETIQEXPNOM',   ' ', 'PRINTOR PACKAGING', CURRENT TIMESTAMP, 'JDC'),
--     (8, 'ATELIER', 'ETIQEXPVILLE', ' ', '45305 ASCOUX',      CURRENT TIMESTAMP, 'JDC');
-- Le profil de connexion DB2 doit pouvoir écrire dans le dossier (/home/etiquettesCAB par défaut).
-- Utilisé par NetPrint.Modules.Atelier.StocksArticles (Services/ParametresStocks).
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('ATELIER', 'DOSSIERETIQCARTON', 'Dossier de l''IFS des étiquettes carton (PDF)',       'C', '/home/etiquettesCAB', 'S', 300),
    ('ATELIER', 'ETIQCARTONL',       'Largeur des étiquettes carton (mm)',                 'C', '100',                 'S', 310),
    ('ATELIER', 'ETIQCARTONH',       'Hauteur des étiquettes carton (mm)',                 'C', '100',                 'S', 320),
    ('ATELIER', 'ETIQEXPNOM',        'Expéditeur des étiquettes carton (défaut : société)', 'C', '',                    'S', 330),
    ('ATELIER', 'ETIQEXPVILLE',      'Ville de l''expéditeur des étiquettes carton',        'C', '',                    'S', 340);
