-- =====================================================================
-- Marges d'impression des offres de prix (recette du 20/11) : remplacent [GENERAL] Gauche / Droite / Haut / Bas
-- d'Offre.ini (menu « Marges » d'Offre.exe, en millimètres, appliquées par iMarge avant l'impression), dans les
-- paramètres de Julien (SAASPARDEF / SAASPARVAL). Niveau société (PANIV = 'S') : saisies dans l'application, menu
-- « ⚙ Paramètres » de l'écran Devis → « Marges d'impression des offres » (SAASPARVAL, PAUSER à blanc).
-- 0 ou vide : la marge du document Word de l'offre est gardée.
-- Utilisé par NetPrint.Modules.Ventes (Services/OffresDevisService, ParametrageOffresService) via NetPrint.Noyau
-- (Parametres/ParametresSaas).
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('OFFRE', 'MARGEGAUCHE', 'Marge gauche des offres (mm)', 'C', '0', 'S', 10),
    ('OFFRE', 'MARGEDROITE', 'Marge droite des offres (mm)', 'C', '0', 'S', 20),
    ('OFFRE', 'MARGEHAUT',   'Marge haute des offres (mm)',  'C', '0', 'S', 30),
    ('OFFRE', 'MARGEBAS',    'Marge basse des offres (mm)',  'C', '0', 'S', 40);
