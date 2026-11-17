"""Génère src/NetPrint.Web.Commun/wwwroot/colonnes.js : la taille en base des colonnes liées aux zones de saisie.

Une zone de saisie qui écrit dans une colonne DB2 porte data-colonne="TABLE.COLONNE" ; saisie.js en tire la limite :
  - texte (CHAR, VARCHAR) : nombre de caractères (maxlength) ;
  - nombre (NUMERIC, DECIMAL, INTEGER, SMALLINT) : chiffres avant la virgule (précision - échelle) et après (échelle).
Sources des tailles :
  1. la cartographie DB2 (colonnes.csv, extraite du catalogue de l'IBM i) ;
  2. puis les scripts db/db2/*.sql du dépôt (CREATE TABLE / ALTER TABLE ... ADD), pour les tables créées depuis.
Seules les colonnes citées par un data-colonne de src/ sont écrites. Le script échoue si une colonne citée est
inconnue, et signale les zones dont le maxlength écrit en dur ne correspond pas à la colonne.

Lancer depuis la racine du dépôt, après tout ajout ou changement de data-colonne :
    python outils/tailles_colonnes.py "C:\\SAAS\\Outils\\RetroDoc Netprint pour SAAS\\cartographie-db2\\colonnes.csv"
(chez David : D:\\docs\\Netprint\\cartographie-db2\\colonnes.csv)
"""
import csv
import json
import re
import sys
from pathlib import Path

SORTIE = Path("src/NetPrint.Web.Commun/wwwroot/colonnes.js")
SCRIPTS = Path("db/db2")
SOURCES = Path("src")

ZONE = re.compile(r"<(?:input|textarea|InputText|InputNumber|InputTextArea)\b[^>]*>", re.S)
COLONNE = re.compile(r'data-colonne="([A-Z0-9_#@$]+)\.([A-Z0-9_#@$]+)"')
# Colonne citée : data-colonne="T.C" dans une balise, colonne: "T.C" / Colonne…="T.C" (paramètre d'un fragment ou d'un
# composant), ou => "T.C" (expression switch qui choisit la colonne, ex. boîtes et réponses d'une ligne de fabrication)
REFERENCE = re.compile(r'(?:data-colonne="|\b[Cc]olonne\w*\s*[:=(]\s*"|=>\s*")([A-Z][A-Z0-9_#@$]{1,9})\.([A-Z][A-Z0-9_#@$]{1,9})"')
MAXLENGTH = re.compile(r'maxlength="(\d+)"')
DEFINITION = re.compile(
    r"\b([A-Z][A-Z0-9_#@$]*)\s+(CHAR|CHARACTER|VARCHAR|NUMERIC|DECIMAL|DEC|INTEGER|INT|SMALLINT|BIGINT)\b\s*(?:\(\s*(\d+)\s*(?:,\s*(\d+))?\s*\))?",
    re.I)


def taille(type_sql: str, longueur: int | None, echelle: int | None) -> list[int] | None:
    t = type_sql.upper()
    if t in ("CHAR", "CHARACTER", "VARCHAR"):
        return [longueur or 1]
    if t in ("NUMERIC", "DECIMAL", "DEC"):
        return [longueur or 5, echelle or 0]
    if t in ("INTEGER", "INT"):
        return [10, 0]
    if t == "SMALLINT":
        return [5, 0]
    if t == "BIGINT":
        return [19, 0]
    return None


def lire_catalogue(chemin: Path) -> dict[str, list[int]]:
    tailles = {}
    with chemin.open(encoding="utf-8-sig", newline="") as f:
        for l in csv.DictReader(f):
            t = taille(l["DATA_TYPE"], int(l["LENGTH"] or 0) or None, int(l["NUMERIC_SCALE"] or 0) or None)
            if t:
                tailles[f'{l["TABLE_NAME"].strip()}.{l["COLUMN_NAME"].strip()}'] = t
    return tailles


def lire_scripts() -> dict[str, list[int]]:
    tailles = {}
    for script in sorted(SCRIPTS.glob("*.sql")):
        texte = re.sub(r"--[^\n]*", "", script.read_text(encoding="utf-8-sig"))
        for m in re.finditer(r"(?:CREATE\s+TABLE|ALTER\s+TABLE)\s+(?:\w+\.)?(\w+)\s*(.*?);", texte, re.S | re.I):
            table, corps = m.group(1).upper(), m.group(2)
            for d in DEFINITION.finditer(corps):
                nom = d.group(1).upper()
                if nom in ("ADD", "COLUMN", "PRIMARY", "KEY", "ALTER", "SET", "DATA", "TYPE"):
                    continue
                t = taille(d.group(2), int(d.group(3)) if d.group(3) else None, int(d.group(4)) if d.group(4) else None)
                if t:
                    tailles[f"{table}.{nom}"] = t
    return tailles


def main() -> int:
    if len(sys.argv) != 2:
        print(__doc__)
        return 2
    tailles = lire_catalogue(Path(sys.argv[1]))
    tailles.update(lire_scripts())

    citees: dict[str, list[str]] = {}
    ecarts = []
    fichiers = sorted([*SOURCES.rglob("*.razor"), *(f for f in SOURCES.rglob("*.cs") if "Ecrans" in f.parts)])
    for fichier in fichiers:
        if "obj" in fichier.parts or "bin" in fichier.parts:
            continue
        texte = fichier.read_text(encoding="utf-8-sig")
        for r in REFERENCE.finditer(texte):
            ligne = texte.count("\n", 0, r.start()) + 1
            lieu = f"{fichier}:{ligne}"
            liste = citees.setdefault(f"{r.group(1)}.{r.group(2)}", [])
            if lieu not in liste:
                liste.append(lieu)
        for z in ZONE.finditer(texte):
            c = COLONNE.search(z.group(0))
            if not c:
                continue
            cle = f"{c.group(1)}.{c.group(2)}"
            ligne = texte.count("\n", 0, z.start()) + 1
            m = MAXLENGTH.search(z.group(0))
            t = tailles.get(cle)
            if m and t and len(t) == 1 and int(m.group(1)) != t[0]:
                ecarts.append(f"{fichier}:{ligne} maxlength={m.group(1)} mais {cle} = {t[0]} caractères")

    inconnues = sorted(c for c in citees if c not in tailles)
    for c in inconnues:
        print(f"COLONNE INCONNUE {c} : {', '.join(citees[c])}")
    for e in ecarts:
        print(f"ÉCART {e}")
    if inconnues:
        return 1

    contenu = {c: tailles[c] for c in sorted(citees)}
    SORTIE.write_text(
        "// Généré par outils/tailles_colonnes.py (cartographie DB2 + db/db2/*.sql) : ne pas modifier à la main.\n"
        "// Taille en base des colonnes liées aux zones de saisie (data-colonne) : [caractères] ou [précision, échelle].\n"
        f"window.netprintColonnes = {json.dumps(contenu, separators=(',', ':'))};\n",
        encoding="utf-8", newline="\r\n")
    print(f"{SORTIE} : {len(contenu)} colonnes, {sum(len(v) for v in citees.values())} citations, {len(ecarts)} écart(s).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
