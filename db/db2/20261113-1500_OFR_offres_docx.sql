-- =====================================================================
-- Offres de prix au format DOCX (remplacent OFFRE, CANOFFRE et OFRTXT en RTF de l'application WinDev Offre).
-- Trois nouvelles tables : OFR200 offres, OFR210 modèles (ex-canevas), OFR220 textes types.
-- OFR100F et OFR105F existent déjà (anciennes offres, WinDev seul, plus utilisées) : d'où la série 200.
-- Analyse et décisions : docs/analyse-offre.md. Les tables RTF d'origine ne sont ni modifiées ni supprimées :
-- le script de conversion (lot O0) les lit et remplit ces tables.
-- Application : une fois, par son auteur, après la fusion (CLAUDE.md). Remplacer NP11F par la bibliothèque visée.
-- =====================================================================

-- ---------- Offre d'une version de devis, par langue (ex-OFFRE : 4 chapitres RTF) ----------
CREATE TABLE NP11F.OFR200 (
    RSOC     NUMERIC(4, 0) NOT NULL,
    RDEV     NUMERIC(5, 0) NOT NULL,                 -- devis
    RVERS    NUMERIC(1, 0) NOT NULL,                 -- version (l'offre vaut pour toutes les hypothèses)
    OFLANG   CHAR(1)       NOT NULL DEFAULT ' ',     -- langue : ' ' français, '1' anglais (ex-OFFRE.TOLANG)
    OFFICH   BLOB(16M)     NOT NULL,                 -- document .docx (entête, corps, prix, pied)
    OFEMPR   CHAR(64)      NOT NULL,                 -- empreinte SHA-256 du .docx : refus d'un dépôt fait sur une version dépassée
    OFORIG   CHAR(1)       NOT NULL DEFAULT 'G',     -- C converti depuis OFFRE, G généré par les modèles, P copié d'un autre devis, D déposé après retouche dans Word
    OFDCRE   TIMESTAMP     NOT NULL DEFAULT CURRENT TIMESTAMP,
    OFPCRE   CHAR(10)      NOT NULL DEFAULT ' ',     -- profil qui l'a créée
    OFDMOD   TIMESTAMP     NOT NULL DEFAULT CURRENT TIMESTAMP,
    OFPMOD   CHAR(10)      NOT NULL DEFAULT ' ',     -- dernier profil qui l'a modifiée
    PRIMARY KEY (RSOC, RDEV, RVERS, OFLANG)
);

LABEL ON TABLE NP11F.OFR200 IS 'Offres de prix (DOCX)';

-- ---------- Modèles d'offre par chapitre (ex-CANOFFRE) ----------
-- Recherche avec repli : sous-catégorie à blanc, puis catégorie à blanc, puis type de produit à blanc.
CREATE TABLE NP11F.OFR210 (
    RSOC     NUMERIC(4, 0) NOT NULL,
    OMTYPD   CHAR(1)       NOT NULL DEFAULT ' ',     -- type de produit (AA0009.TTYPDT), blanc = tous (ex-RTYPPDT)
    RCAT     CHAR(2)       NOT NULL DEFAULT ' ',     -- catégorie, blanc = toutes
    RSCAT    CHAR(2)       NOT NULL DEFAULT ' ',     -- sous-catégorie, blanc = toutes
    OMCHAP   CHAR(1)       NOT NULL,                 -- chapitre : E entête, C corps, P prix, I pied (ex-CHAPITRE)
    OMLANG   CHAR(1)       NOT NULL DEFAULT ' ',     -- langue : ' ' français, '1' anglais (ex-CLANG)
    OMPRES   CHAR(1)       NOT NULL DEFAULT ' ',     -- présentation : B brochure / L liasse (corps), H horizontale / V verticale (prix)
    OMFICH   BLOB(16M)     NOT NULL,                 -- modèle .docx avec les mots-clés <$XXXX> et les blocs <DETAIL>…
    OMORIG   CHAR(1)       NOT NULL DEFAULT 'S',     -- C converti depuis CANOFFRE, S saisi dans l'application
    OMDMOD   TIMESTAMP     NOT NULL DEFAULT CURRENT TIMESTAMP,
    OMPMOD   CHAR(10)      NOT NULL DEFAULT ' ',
    PRIMARY KEY (RSOC, OMTYPD, RCAT, RSCAT, OMCHAP, OMLANG)
);

LABEL ON TABLE NP11F.OFR210 IS 'Modèles d''offre de prix (DOCX)';

-- ---------- Textes types à insérer dans une offre (ex-OFRTXT, commune à toutes les sociétés) ----------
CREATE TABLE NP11F.OFR220 (
    OTID     INTEGER       NOT NULL GENERATED ALWAYS AS IDENTITY (START WITH 1 INCREMENT BY 1),
    OTPROF   CHAR(10)      NOT NULL DEFAULT ' ',     -- blanc : texte commun ; sinon profil propriétaire (texte personnel)
    OTDESI   VARCHAR(100)  NOT NULL,                 -- désignation (ex-OFRTXT.DESIGN)
    OTFICH   BLOB(16M)     NOT NULL,                 -- texte .docx
    OTORIG   CHAR(1)       NOT NULL DEFAULT 'S',     -- C converti depuis OFRTXT, S saisi dans l'application
    OTDMOD   TIMESTAMP     NOT NULL DEFAULT CURRENT TIMESTAMP,
    OTPMOD   CHAR(10)      NOT NULL DEFAULT ' ',
    PRIMARY KEY (OTID)
);

CREATE INDEX NP11F.OFR220L1 ON NP11F.OFR220 (OTPROF, OTDESI);

LABEL ON TABLE NP11F.OFR220 IS 'Textes types d''offre de prix (DOCX)';

-- Journalisation OBLIGATOIRE (l'application et l'outil de conversion écrivent sous transaction ; sans journal : SQL7008) :
-- STRJRNPF FILE(NP11F/OFR200) JRN(NP11JRN/JRN) IMAGES(*BOTH)
-- STRJRNPF FILE(NP11F/OFR210) JRN(NP11JRN/JRN) IMAGES(*BOTH)
-- STRJRNPF FILE(NP11F/OFR220) JRN(NP11JRN/JRN) IMAGES(*BOTH)
