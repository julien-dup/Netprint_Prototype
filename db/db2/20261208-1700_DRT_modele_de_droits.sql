-- =====================================================================
-- Nouveau modèle de droits (chantier « Administration et droits », étape 3) : utilisateurs, présence par société,
-- services à niveaux, affectations, exceptions personnelles, et état de la reprise.
-- Conception : docs/superpowers/specs/2026-12-08-administration-droits-design.md (§ 5.1 à 5.5, 5.9).
-- Nouvelles tables, écrites par NetPrint.Web seul (Noyau, ModeleNouveauDb2), lues plus tard par le serveur MCP PHP.
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- Tant que Droits:Modele vaut Ancien (défaut), ces tables ne décident de rien : elles ne servent qu'à la reprise.
-- =====================================================================

-- Utilisateur : une personne (ou un poste partagé), commune à toutes les sociétés du serveur
CREATE TABLE NP11F.DRTUTI (
    UID      INTEGER       NOT NULL GENERATED ALWAYS AS IDENTITY (START WITH 1 INCREMENT BY 1),
    UNOM     VARCHAR(80)   NOT NULL,
    UACTIF   CHAR(1)       NOT NULL DEFAULT 'O',     -- O actif, N désactivé (plus aucune connexion)
    UORIG    VARCHAR(40)   NOT NULL DEFAULT '',      -- origine : « AI00F:profil » pour un profil repris ; vide = créé dans le web
    UINI     CHAR(3)       NOT NULL DEFAULT '',      -- initiales
    UFAB     CHAR(1)       NOT NULL DEFAULT 'N',     -- fabricant O/N
    UMEL     VARCHAR(80)   NOT NULL DEFAULT '',      -- adresse mail interne
    UMELE    VARCHAR(80)   NOT NULL DEFAULT '',      -- adresse mail externe
    UCNX     TIMESTAMP,                              -- dernière connexion (null = jamais)
    PRIMARY KEY (UID)
);

CREATE INDEX NP11F.DRTUTIL1 ON NP11F.DRTUTI (UORIG);

LABEL ON TABLE NP11F.DRTUTI IS 'Droits : utilisateurs';
LABEL ON COLUMN NP11F.DRTUTI (
    UID    IS 'Utilisateur',
    UNOM   IS 'Nom',
    UACTIF IS 'Actif O/N',
    UORIG  IS 'Origine (reprise)',
    UINI   IS 'Initiales',
    UFAB   IS 'Fabricant O/N',
    UMEL   IS 'Mail interne',
    UMELE  IS 'Mail externe',
    UCNX   IS 'Dernière connexion'
);

-- Présence d'un utilisateur sur une société : son code (celui écrit dans les tables métier), son représentant, sa portée
CREATE TABLE NP11F.DRTPRE (
    UID      INTEGER       NOT NULL,
    RSOC     NUMERIC(4, 0) NOT NULL,
    UCODE    CHAR(10)      NOT NULL,                 -- code sur cette société (le profil qu'il y utilisait), en majuscules
    RREPR    NUMERIC(3, 0),                          -- représentant (null = aucun)
    UPORTE   CHAR(1)       NOT NULL DEFAULT ' ',     -- portée réglée : blanc = par défaut, M = mes dossiers, T = tous les dossiers
    PRIMARY KEY (UID, RSOC),
    CONSTRAINT NP11F.DRTPREU1 UNIQUE (RSOC, UCODE),
    FOREIGN KEY (UID) REFERENCES NP11F.DRTUTI (UID) ON DELETE CASCADE
);

LABEL ON TABLE NP11F.DRTPRE IS 'Droits : utilisateur sur une société';
LABEL ON COLUMN NP11F.DRTPRE (
    UID    IS 'Utilisateur',
    RSOC   IS 'Société',
    UCODE  IS 'Code sur la société',
    RREPR  IS 'Représentant',
    UPORTE IS 'Portée M/T/blanc'
);

-- Service (équipe), commun à toutes les sociétés du serveur
CREATE TABLE NP11F.DRTSRV (
    SID      INTEGER       NOT NULL GENERATED ALWAYS AS IDENTITY (START WITH 1 INCREMENT BY 1),
    SNOM     VARCHAR(60)   NOT NULL,
    SLIMIT   CHAR(1)       NOT NULL DEFAULT 'N',     -- O : ses simples membres ne voient par défaut que leurs dossiers
    SORIG    VARCHAR(40)   NOT NULL DEFAULT '',      -- origine : « AI00F:groupe » pour un groupe repris ; vide = créé dans le web
    SMODELE  VARCHAR(40)   NOT NULL DEFAULT '',      -- modèle type Axilog dont il vient (vide = aucun)
    PRIMARY KEY (SID)
);

LABEL ON TABLE NP11F.DRTSRV IS 'Droits : services';
LABEL ON COLUMN NP11F.DRTSRV (
    SID     IS 'Service',
    SNOM    IS 'Nom',
    SLIMIT  IS 'Membres limités O/N',
    SORIG   IS 'Origine (reprise)',
    SMODELE IS 'Modèle type'
);

-- Droit donné par un service, à partir d'un niveau (1 membre, 2 chef de service, 3 direction)
CREATE TABLE NP11F.DRTSRD (
    SID      INTEGER       NOT NULL,
    DCODE    VARCHAR(60)   NOT NULL,                 -- code du droit (catalogue déclaré par les modules, ex. commandes.supprimer)
    DNIV     SMALLINT      NOT NULL DEFAULT 1,
    PRIMARY KEY (SID, DCODE),
    FOREIGN KEY (SID) REFERENCES NP11F.DRTSRV (SID) ON DELETE CASCADE
);

LABEL ON TABLE NP11F.DRTSRD IS 'Droits : droits d''un service';
LABEL ON COLUMN NP11F.DRTSRD (
    SID   IS 'Service',
    DCODE IS 'Droit',
    DNIV  IS 'Niveau 1/2/3'
);

-- Affectation d'un utilisateur à un service, sur une société, avec son niveau
CREATE TABLE NP11F.DRTAFF (
    UID      INTEGER       NOT NULL,
    RSOC     NUMERIC(4, 0) NOT NULL,
    SID      INTEGER       NOT NULL,
    ANIV     SMALLINT      NOT NULL DEFAULT 1,       -- 1 membre, 2 chef de service, 3 direction
    PRIMARY KEY (UID, RSOC, SID),
    FOREIGN KEY (UID, RSOC) REFERENCES NP11F.DRTPRE (UID, RSOC) ON DELETE CASCADE,
    FOREIGN KEY (SID) REFERENCES NP11F.DRTSRV (SID) ON DELETE RESTRICT
);

LABEL ON TABLE NP11F.DRTAFF IS 'Droits : affectations aux services';
LABEL ON COLUMN NP11F.DRTAFF (
    UID  IS 'Utilisateur',
    RSOC IS 'Société',
    SID  IS 'Service',
    ANIV IS 'Niveau 1/2/3'
);

-- Exception personnelle sur une société : un droit en plus (+) ou en moins (-) de ses services
CREATE TABLE NP11F.DRTEXC (
    UID      INTEGER       NOT NULL,
    RSOC     NUMERIC(4, 0) NOT NULL,
    DCODE    VARCHAR(60)   NOT NULL,
    ESENS    CHAR(1)       NOT NULL,                 -- + donné en plus, - retiré
    PRIMARY KEY (UID, RSOC, DCODE),
    FOREIGN KEY (UID, RSOC) REFERENCES NP11F.DRTPRE (UID, RSOC) ON DELETE CASCADE
);

LABEL ON TABLE NP11F.DRTEXC IS 'Droits : exceptions personnelles';
LABEL ON COLUMN NP11F.DRTEXC (
    UID   IS 'Utilisateur',
    RSOC  IS 'Société',
    DCODE IS 'Droit',
    ESENS IS 'Sens +/-'
);

-- Historique : la reprise, puis chaque changement fait à l'administration (qui, quand, quoi), dans la même transaction
CREATE TABLE NP11F.DRTHIS (
    HID      INTEGER       NOT NULL GENERATED ALWAYS AS IDENTITY (START WITH 1 INCREMENT BY 1),
    HDATE    TIMESTAMP     NOT NULL DEFAULT CURRENT TIMESTAMP,
    HAUTEUR  CHAR(10)      NOT NULL,                 -- code de l'administrateur
    HACTION  CHAR(1)       NOT NULL,                 -- R reprise ; les autres actions viennent avec les écrans d'administration
    HSUJET   VARCHAR(80)   NOT NULL DEFAULT '',
    HAVANT   VARCHAR(400)  NOT NULL DEFAULT '',
    HAPRES   VARCHAR(400)  NOT NULL DEFAULT '',
    PRIMARY KEY (HID)
);

LABEL ON TABLE NP11F.DRTHIS IS 'Droits : historique';
LABEL ON COLUMN NP11F.DRTHIS (
    HID     IS 'Numéro',
    HDATE   IS 'Date',
    HAUTEUR IS 'Administrateur',
    HACTION IS 'Action',
    HSUJET  IS 'Sujet',
    HAVANT  IS 'Avant',
    HAPRES  IS 'Après'
);

-- Journalisation (la reprise et l'administration écrivent en transaction, images avant / après pour l'audit) :
-- STRJRNPF FILE(NP11F/DRTUTI NP11F/DRTPRE NP11F/DRTSRV NP11F/DRTSRD NP11F/DRTAFF NP11F/DRTEXC NP11F/DRTHIS) JRN(NP11JRN/JRN) IMAGES(*BOTH)

-- Protection (conception § 5.12) : aucun profil utilisateur ne modifie ces tables en ODBC ou en 5250.
-- <SERVICE_WEB> = compte de service de NetPrint.Web, <SERVICE_MCP> = profil du serveur MCP PHP (lecture).
-- GRTOBJAUT OBJ(NP11F/DRT*) OBJTYPE(*FILE) USER(*PUBLIC) AUT(*EXCLUDE)
-- GRTOBJAUT OBJ(NP11F/DRT*) OBJTYPE(*FILE) USER(<SERVICE_WEB>) AUT(*CHANGE)
-- GRTOBJAUT OBJ(NP11F/DRT*) OBJTYPE(*FILE) USER(<SERVICE_MCP>) AUT(*USE)
