-- =====================================================================
-- Modèles d'import de commandes Excel (quelle colonne contient l'article, la quantité, la date…), par société,
-- communs à tous les clients (RGEN = RCLI = 0) ou propres à un client.
-- Nouvelle table : remplace les sections [TraitementN] du fichier ImportCde.Ini que chaque poste WinDev (ImportCommande)
-- gardait pour lui. Utilisée par NetPrint.Modules.Ventes (Donnees/ModelesImportDb2).
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- Sans cette table, l'import fonctionne avec les modèles d'un fichier .ini chargé à l'écran (non enregistrés).
-- =====================================================================

CREATE TABLE NP11F.NEGIMPM (
    IMID     INTEGER       NOT NULL GENERATED ALWAYS AS IDENTITY (START WITH 1 INCREMENT BY 1),
    RSOC     NUMERIC(4, 0) NOT NULL,
    IMNOM    VARCHAR(60)   NOT NULL,                 -- nom du modèle (Nom du .ini)
    RGEN     NUMERIC(6, 0) NOT NULL DEFAULT 0,       -- client du modèle (0 / 0 : tous les clients)
    RCLI     NUMERIC(7, 0) NOT NULL DEFAULT 0,
    IMTYPE   CHAR(1)       NOT NULL DEFAULT '1',     -- TypeTraitement : 1 détail, 2 planches de sous-références
    IMGENL   CHAR(1)       NOT NULL DEFAULT '2',     -- GenLigne : D à la demande, A lignes normales, 2 à la demande + appels, E appels sur l'existant
    IMREFA   CHAR(1)       NOT NULL DEFAULT 'A',     -- RefArt : R référence imprimée, A code article
    IMLTIT   NUMERIC(5, 0) NOT NULL DEFAULT 0,       -- NLigneEntete : ligne des titres
    IMLDEB   NUMERIC(5, 0) NOT NULL DEFAULT 0,       -- NLigneDebut : première ligne de données
    IMPCDE   NUMERIC(5, 0) NOT NULL DEFAULT 0,       -- ColonneDe : première colonne des planches
    IMPCA    NUMERIC(5, 0) NOT NULL DEFAULT 0,       -- ColonneA : dernière colonne des planches
    IMPLAP   NUMERIC(5, 0) NOT NULL DEFAULT 0,       -- LigneNAppelPlanche : ligne du n° d'appel des planches
    IMPLQT   NUMERIC(5, 0) NOT NULL DEFAULT 0,       -- LigneQteGlobale : ligne de la quantité des planches
    IMCOLS   VARCHAR(1000) NOT NULL DEFAULT '',      -- colonnes « Article=4;Quantite=12;DateLivraison=1… » (Col… du .ini)
    IMINTD   CHAR(1)       NOT NULL DEFAULT 'N',     -- IntDesLigneCde : désignation de la fiche article
    IMINTP   CHAR(1)       NOT NULL DEFAULT 'N',     -- IntPrixVente : prix de la fiche article
    IMINTU   CHAR(1)       NOT NULL DEFAULT 'N',     -- IntUniteVente : unité de la fiche article
    IMINTR   CHAR(1)       NOT NULL DEFAULT 'N',     -- IntPrixRevient : prix de revient de la fiche article
    IMPROF   CHAR(10)      NOT NULL DEFAULT ' ',     -- dernier profil qui l'a modifié
    IMDTMO   TIMESTAMP     NOT NULL DEFAULT CURRENT TIMESTAMP,
    PRIMARY KEY (IMID)
);

CREATE INDEX NP11F.NEGIMPML1 ON NP11F.NEGIMPM (RSOC, RGEN, RCLI, IMNOM);

LABEL ON TABLE NP11F.NEGIMPM IS 'Modèles d''import de commandes Excel';

-- Journalisation (comme les autres tables écrites par l'application) :
-- STRJRNPF FILE(NP11F/NEGIMPM) JRN(NP11JRN/JRN) IMAGES(*BOTH)
