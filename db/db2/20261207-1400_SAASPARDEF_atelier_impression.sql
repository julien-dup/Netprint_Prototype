-- =====================================================================
-- Tablette « Produits finis » (module Atelier, lot T2, 07/12/2026) : profil d'impression des étiquettes SSCC rééditées
-- (paramètre « operateur » de FEN_Param de ProduitsFinisPPG, transmis par GRAediteEtiquetteSSCC au programme DOS158NAV).
-- Par opérateur (PAUSER = login USERS_TAB) ou pour la société (PAUSER à blanc), par exemple :
--   INSERT INTO NP11F.SAASPARVAL (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD) VALUES
--     (8, 'ATELIER', 'PROFILIMPR', ' ', 'ATELIER1', CURRENT TIMESTAMP, 'JDC');
-- Vide : DOS158NAV reçoit un profil à blanc (comme un terminal sans paramètre « operateur »).
-- Utilisé par NetPrint.Modules.Atelier.ProduitsFinis (Services/AtelierService.ReediterEtiquetteAsync).
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('ATELIER', 'PROFILIMPR', 'Profil d''impression des étiquettes SSCC (tablette)', 'C', '', 'S', 160);
