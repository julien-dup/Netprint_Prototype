-- =====================================================================
-- Répertoires des PDF des outils et des formes de découpe (lot P3d de la Production), dans les paramètres de Julien
-- (SAASPARDEF / SAASPARVAL) au lieu des fichiers .ini des postes WinDev :
--   - PDFOUTILS   : outils (FOU001P.OTCHEPDF), GestionOutils.ini [GENERAL] Chemin ;
--   - PDFFORMES   : formes de découpe (FDD010.FDCHEPDF), FormeDecoupe.Ini [GENERAL] CheminPDF ;
--   - PDFFORMEETU : PDF d'étude des formes (FDD010.FDPDFETU), FormeDecoupe.Ini [GENERAL] CheminPDFEtude.
-- Le paramètre existant OUTILS / CHEMINPDF reste celui des outils plats.
-- Niveau société (PANIV = 'S') : la valeur de chaque société est à saisir dans SAASPARVAL (répertoire relevé dans les .ini
-- d'un poste), par exemple :
--   INSERT INTO NP11F.SAASPARVAL (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD)
--   VALUES (8, 'PRODUCTION', 'PDFFORMES', ' ', '\\serveur\partage\Formes', CURRENT TIMESTAMP, 'DLP');
-- Utilisé par NetPrint.Modules.Production (Services/OutilsElement) via NetPrint.Noyau (Parametres/ParametresSaas).
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('PRODUCTION', 'PDFOUTILS',   'Répertoire des PDF des outils',             'C', '', 'S', 10),
    ('PRODUCTION', 'PDFFORMES',   'Répertoire des PDF des formes de découpe',  'C', '', 'S', 20),
    ('PRODUCTION', 'PDFFORMEETU', 'Répertoire des PDF d''étude des formes',    'C', '', 'S', 30);
