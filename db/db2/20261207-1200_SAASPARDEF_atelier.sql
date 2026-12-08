-- =====================================================================
-- Tablette « Produits finis » (module Atelier, lot T0, 07/12/2026) : paramètres de la tablette par société, dans les
-- paramètres de Julien (SAASPARDEF / SAASPARVAL, domaine ATELIER), au lieu des paramètres de chaque terminal (FEN_Param de
-- ProduitsFinisPPG) et du custom.ini de l'installation PHP (docs/logistique/fiches/WebServicesPHP.md § 2.4).
-- Niveau société (PANIV = 'S') : la valeur de chaque société est à saisir dans SAASPARVAL, PAUSER à blanc, par exemple
-- (valeurs de Graphidecor / PPG relevées dans custom.ini) :
--   INSERT INTO NP11F.SAASPARVAL (RSOC, PADOM, PACLE, PAUSER, PAVAL, PADMOD, PAUMOD) VALUES
--     (8, 'ATELIER', 'DEPOTRECEPNP',   ' ', '1',       CURRENT TIMESTAMP, 'JDC'),
--     (8, 'ATELIER', 'DEPOTRECEPP',    ' ', '3',       CURRENT TIMESTAMP, 'JDC'),
--     (8, 'ATELIER', 'EMPLTRANSIT',    ' ', 'TRANSIT', CURRENT TIMESTAMP, 'JDC');
-- T0 lit DEPOTRECEPNP (dépôt affiché dans le bandeau et contrôlé à la connexion, comme PPGlogin) ; les autres servent aux
-- lots suivants. Les valeurs par défaut (PADEF) sont celles du custom.ini de Graphidecor / PPG.
-- Utilisé par NetPrint.Modules.Atelier.ProduitsFinis (Donnees/AtelierDb2.ParametreAsync, Services/ParametresAtelier).
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

INSERT INTO NP11F.SAASPARDEF (PADOM, PACLE, PALIB, PATYPE, PADEF, PANIV, PAORD) VALUES
    ('ATELIER', 'DEPOTRECEPNP',    'Dépôt de réception, stock non payé (tablette)',          'C', '',        'S', 10),
    ('ATELIER', 'DEPOTRECEPP',     'Dépôt de réception, stock payé (tablette)',              'C', '',        'S', 20),
    ('ATELIER', 'DEPOTPRINCIPAL',  'Dépôt principal (contractuel)',                          'C', '1',       'S', 30),
    ('ATELIER', 'DEPOTSURPLUS',    'Dépôt surplus',                                          'C', '2',       'S', 40),
    ('ATELIER', 'DEPOTPRINCIPALP', 'Dépôt principal, stock payé',                            'C', '3',       'S', 50),
    ('ATELIER', 'DEPOTKIMMEL',     'Dépôt Kimmel (entrepôt externe)',                        'C', '21',      'S', 60),
    ('ATELIER', 'DEPOTKIMMELP',    'Dépôt Kimmel, stock payé',                               'C', '23',      'S', 70),
    ('ATELIER', 'DEPOTSDEPRECIES', 'Dépôts dépréciés (séparés par des virgules)',            'C', '4',       'S', 80),
    ('ATELIER', 'EMPLMS',          'Emplacement de mise en stock par défaut',                'C', '888',     'S', 90),
    ('ATELIER', 'EMPLPREPA',       'Emplacement de préparation (OPR)',                       'C', 'PREPA',   'S', 100),
    ('ATELIER', 'EMPLPREBL',       'Emplacement des palettes pointées sur un pré-BL',        'C', 'DESTOCK', 'S', 110),
    ('ATELIER', 'EMPLTRANSIT',     'Emplacement de transit (envoi Kimmel)',                  'C', 'TRANSIT', 'S', 120),
    ('ATELIER', 'EMPLDESTOCK',     'Emplacement de déstockage',                              'C', 'DESTOCK', 'S', 130),
    ('ATELIER', 'TYPESTOCKPF',     'Type de stock des produits finis',                       'C', 'P1',      'S', 140),
    ('ATELIER', 'PARTIEFIXESSCC',  'Préfixe GS1 d''un SSCC saisi sur 9 chiffres',            'C', '',        'S', 150);
