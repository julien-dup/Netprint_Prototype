-- =====================================================================
-- Nouveau modèle de droits : contrôles ajoutés après relecture du script 20261208-1700_DRT_modele_de_droits.sql.
-- À appliquer après lui, une fois, par son auteur. Remplacer NP11F par la bibliothèque visée.
--   - valeurs permises : une valeur inattendue ne doit jamais se lire comme « actif » ou comme un niveau élevé ;
--   - code d'une présence en majuscules et non vide (l'unicité de la base distingue la casse, pas la lecture) ;
--   - origine unique : un profil ou un groupe repris ne peut pas exister deux fois (reprises lancées en même temps) ;
--   - historique : de quoi tracer une grille de service entière et retrouver les changements d'un utilisateur.
-- =====================================================================

ALTER TABLE NP11F.DRTUTI ADD CONSTRAINT NP11F.DRTUTIC1 CHECK (UACTIF IN ('O', 'N'));
ALTER TABLE NP11F.DRTUTI ADD CONSTRAINT NP11F.DRTUTIC2 CHECK (UFAB IN ('O', 'N'));
ALTER TABLE NP11F.DRTPRE ADD CONSTRAINT NP11F.DRTPREC1 CHECK (UPORTE IN (' ', 'M', 'T'));
ALTER TABLE NP11F.DRTPRE ADD CONSTRAINT NP11F.DRTPREC2 CHECK (UCODE = UPPER(UCODE) AND UCODE <> ' ');
ALTER TABLE NP11F.DRTSRV ADD CONSTRAINT NP11F.DRTSRVC1 CHECK (SLIMIT IN ('O', 'N'));
ALTER TABLE NP11F.DRTSRD ADD CONSTRAINT NP11F.DRTSRDC1 CHECK (DNIV IN (1, 2, 3));
ALTER TABLE NP11F.DRTAFF ADD CONSTRAINT NP11F.DRTAFFC1 CHECK (ANIV IN (1, 2, 3));
ALTER TABLE NP11F.DRTEXC ADD CONSTRAINT NP11F.DRTEXCC1 CHECK (ESENS IN ('+', '-'));

-- Origine : null pour ce qui est créé dans le web, unique pour ce qui est repris
ALTER TABLE NP11F.DRTUTI ALTER COLUMN UORIG DROP DEFAULT;
ALTER TABLE NP11F.DRTUTI ALTER COLUMN UORIG DROP NOT NULL;
UPDATE NP11F.DRTUTI SET UORIG = NULL WHERE UORIG = '';
DROP INDEX NP11F.DRTUTIL1;
CREATE UNIQUE WHERE NOT NULL INDEX NP11F.DRTUTIL1 ON NP11F.DRTUTI (UORIG);

ALTER TABLE NP11F.DRTSRV ALTER COLUMN SORIG DROP DEFAULT;
ALTER TABLE NP11F.DRTSRV ALTER COLUMN SORIG DROP NOT NULL;
UPDATE NP11F.DRTSRV SET SORIG = NULL WHERE SORIG = '';
CREATE UNIQUE WHERE NOT NULL INDEX NP11F.DRTSRVL1 ON NP11F.DRTSRV (SORIG);

-- Historique : avant / après assez longs pour une grille de service, et les objets concernés (sans clé étrangère :
-- l'historique survit à ce qu'il décrit)
ALTER TABLE NP11F.DRTHIS ALTER COLUMN HAVANT SET DATA TYPE VARCHAR(4000);
ALTER TABLE NP11F.DRTHIS ALTER COLUMN HAPRES SET DATA TYPE VARCHAR(4000);
ALTER TABLE NP11F.DRTHIS ADD COLUMN HAUTUID INTEGER;        -- utilisateur de l'administrateur (HAUTEUR n'est que son code)
ALTER TABLE NP11F.DRTHIS ADD COLUMN HUID INTEGER;           -- utilisateur concerné
ALTER TABLE NP11F.DRTHIS ADD COLUMN HRSOC NUMERIC(4, 0);    -- société concernée
ALTER TABLE NP11F.DRTHIS ADD COLUMN HSID INTEGER;           -- service concerné

LABEL ON COLUMN NP11F.DRTHIS (
    HAUTUID IS 'Administrateur (utilisateur)',
    HUID    IS 'Utilisateur concerné',
    HRSOC   IS 'Société concernée',
    HSID    IS 'Service concerné'
);
