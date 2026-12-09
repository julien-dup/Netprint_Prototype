-- =====================================================================
-- Nouveau modèle de droits : droits résultants publiés pour le serveur MCP (PHP, dépôt mcp-netprint).
-- Conception : docs/superpowers/specs/2026-12-08-administration-droits-design.md (§ 5.11).
-- Une ligne = un droit du serveur MCP (codes « mcp.* », NetPrint.Noyau DroitsMcp) qu'un utilisateur actif a sur une société.
-- Écrite par NetPrint.Web seul (Noyau, ModeleNouveauDb2), dans la transaction de chaque changement d'administration et de
-- la reprise ; le serveur MCP la lit, en lecture seule, et ne calcule aucun droit lui-même. Pas de ligne = refusé.
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- À appliquer après 20261208-1700_DRT_modele_de_droits.sql. Sans cette table, les écritures de l'administration échouent.
-- =====================================================================

CREATE TABLE NP11F.DRTRES (
    UID      INTEGER       NOT NULL,
    RSOC     NUMERIC(4, 0) NOT NULL,
    DCODE    VARCHAR(60)   NOT NULL,                 -- code du droit (ex. mcp.devis.lire)
    PRIMARY KEY (UID, RSOC, DCODE),
    FOREIGN KEY (UID, RSOC) REFERENCES NP11F.DRTPRE (UID, RSOC) ON DELETE CASCADE
);

LABEL ON TABLE NP11F.DRTRES IS 'Droits : droits résultants publiés (MCP)';
LABEL ON COLUMN NP11F.DRTRES (
    UID   IS 'Utilisateur',
    RSOC  IS 'Société',
    DCODE IS 'Droit'
);

-- Journalisation, obligatoire : la table est écrite dans la même transaction que les autres tables DRT*
-- (même journal qu'elles ; sur NP11F : NP11JRN/JRN)
-- STRJRNPF FILE(NP11F/DRTRES) JRN(NP11JRN/JRN) IMAGES(*BOTH)

-- Droits de l'objet, par client : *PUBLIC *EXCLUDE, *CHANGE pour le compte de service web, *USE pour le compte du MCP
