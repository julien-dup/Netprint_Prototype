-- =====================================================================
-- Connexion Entra ID (Microsoft 365) : organisations autorisées, correspondance
-- (organisation, utilisateur Microsoft, société) → profil NetPrint, et historique des changements.
-- Conception : docs/superpowers/specs/2026-12-04-connexion-entra-id-design.md (§ 5.1, § 5.6 point 1).
-- Nouvelles tables, utilisées par NetPrint.Web (Noyau, CorrespondancesEntraDb2) et lues par le serveur MCP PHP.
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- Sans ces tables, seule la connexion par profil IBM i fonctionne (Authentification:Mode = IbmI, défaut).
-- =====================================================================

-- Organisations Microsoft (tenants) autorisées à se connecter : une application Entra ouverte à plusieurs
-- organisations accepte par défaut n'importe laquelle ; seules celles listées ici et actives passent.
CREATE TABLE NP11F.PRTENTT (
    ETID     CHAR(36)      NOT NULL,                 -- identifiant de l'organisation (tenantId, GUID en minuscules)
    ENOM     VARCHAR(80)   NOT NULL,                 -- nom affiché (ex. « Imprimerie Dupont »)
    EACTIF   CHAR(1)       NOT NULL DEFAULT 'O',     -- O active, N désactivée (sessions coupées à la revérification)
    PRIMARY KEY (ETID)
);

LABEL ON TABLE NP11F.PRTENTT IS 'Connexion Entra : organisations autorisées';
LABEL ON COLUMN NP11F.PRTENTT (
    ETID   IS 'Organisation (tenantId)',
    ENOM   IS 'Nom de l''organisation',
    EACTIF IS 'Active O/N'
);

-- Correspondance utilisateur Microsoft → profil NetPrint, par société. Résolution : la ligne de la société,
-- sinon la ligne RSOC = 0 (toutes les autres sociétés), sinon pas d'accès.
CREATE TABLE NP11F.PRTENTU (
    ETID     CHAR(36)      NOT NULL,                 -- organisation (tenantId)
    EOID     CHAR(36)      NOT NULL,                 -- utilisateur Microsoft (objectId, GUID en minuscules)
    RSOC     NUMERIC(4, 0) NOT NULL DEFAULT 0,       -- société, 0 = toutes les autres
    RPRF     CHAR(10)      NOT NULL,                 -- profil NetPrint (AI00F) utilisé pour cette société
    ENOMU    VARCHAR(120)  NOT NULL DEFAULT '',      -- nom et adresse Microsoft au moment de la liaison (affichage)
    ECREE    TIMESTAMP     NOT NULL DEFAULT CURRENT TIMESTAMP,
    ECREEP   CHAR(10)      NOT NULL,                 -- profil de l'administrateur qui a fait la liaison
    EUTIL    TIMESTAMP,                              -- dernière connexion par cette ligne (null = jamais)
    PRIMARY KEY (ETID, EOID, RSOC),
    FOREIGN KEY (ETID) REFERENCES NP11F.PRTENTT (ETID) ON DELETE RESTRICT
);

CREATE INDEX NP11F.PRTENTUL1 ON NP11F.PRTENTU (RPRF);

LABEL ON TABLE NP11F.PRTENTU IS 'Connexion Entra : utilisateur -> profil';
LABEL ON COLUMN NP11F.PRTENTU (
    ETID   IS 'Organisation (tenantId)',
    EOID   IS 'Utilisateur (objectId)',
    RSOC   IS 'Société (0 = toutes)',
    RPRF   IS 'Profil NetPrint',
    ENOMU  IS 'Nom Microsoft',
    ECREE  IS 'Créée le',
    ECREEP IS 'Créée par',
    EUTIL  IS 'Dernière utilisation'
);

-- Historique de chaque changement fait à l'administration (qui, quand, avant / après), écrit dans la même
-- transaction que le changement.
CREATE TABLE NP11F.PRTENTH (
    HID      INTEGER       NOT NULL GENERATED ALWAYS AS IDENTITY (START WITH 1 INCREMENT BY 1),
    HDATE    TIMESTAMP     NOT NULL DEFAULT CURRENT TIMESTAMP,
    HPROF    CHAR(10)      NOT NULL,                 -- profil de l'administrateur
    HACTION  CHAR(1)       NOT NULL,                 -- A ajout, M modification, S suppression, O organisation
    HAVANT   VARCHAR(400)  NOT NULL DEFAULT '',      -- ligne avant (vide pour un ajout)
    HAPRES   VARCHAR(400)  NOT NULL DEFAULT '',      -- ligne après (vide pour une suppression)
    PRIMARY KEY (HID)
);

LABEL ON TABLE NP11F.PRTENTH IS 'Connexion Entra : historique';
LABEL ON COLUMN NP11F.PRTENTH (
    HID     IS 'Numéro',
    HDATE   IS 'Date',
    HPROF   IS 'Administrateur',
    HACTION IS 'Action A/M/S/O',
    HAVANT  IS 'Avant',
    HAPRES  IS 'Après'
);

-- Journalisation (transactions de l'écran d'administration, et images avant / après pour l'audit) :
-- STRJRNPF FILE(NP11F/PRTENTT NP11F/PRTENTU NP11F/PRTENTH) JRN(NP11JRN/JRN) IMAGES(*BOTH)

-- Protection (spec § 5.6 point 1) : aucun profil utilisateur ne peut modifier ces tables en ODBC ou en 5250.
-- <SERVICE_WEB> = compte de service de NetPrint.Web, <SERVICE_MCP> = profil du serveur MCP PHP.
-- GRTOBJAUT OBJ(NP11F/PRTENTT) OBJTYPE(*FILE) USER(*PUBLIC) AUT(*EXCLUDE)
-- GRTOBJAUT OBJ(NP11F/PRTENTU) OBJTYPE(*FILE) USER(*PUBLIC) AUT(*EXCLUDE)
-- GRTOBJAUT OBJ(NP11F/PRTENTH) OBJTYPE(*FILE) USER(*PUBLIC) AUT(*EXCLUDE)
-- GRTOBJAUT OBJ(NP11F/PRTENTT) OBJTYPE(*FILE) USER(<SERVICE_WEB>) AUT(*CHANGE)
-- GRTOBJAUT OBJ(NP11F/PRTENTU) OBJTYPE(*FILE) USER(<SERVICE_WEB>) AUT(*CHANGE)
-- GRTOBJAUT OBJ(NP11F/PRTENTH) OBJTYPE(*FILE) USER(<SERVICE_WEB>) AUT(*CHANGE)
-- GRTOBJAUT OBJ(NP11F/PRTENTT) OBJTYPE(*FILE) USER(<SERVICE_MCP>) AUT(*USE)
-- GRTOBJAUT OBJ(NP11F/PRTENTU) OBJTYPE(*FILE) USER(<SERVICE_MCP>) AUT(*USE)
-- (l'index PRTENTUL1 suit les droits de sa table : même GRTOBJAUT sur NP11F/PRTENTUL1 si l'outil SQL l'exige)
