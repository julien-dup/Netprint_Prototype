"""Livret PDF du guide utilisateur, à partir des fiches générées par les parcours (docs/guide-utilisateur).

- page de garde (titre, date) et sommaire cliquable ;
- une fiche par page nouvelle ; une étape d'une fiche pas à pas reste d'un seul tenant (titre, texte, capture) ;
- en-tête et pied de page (titre du livret, n° de page / nombre de pages) ;
- un PDF joint à une fiche (marque <!-- pdf: chemin -->, par exemple le récapitulatif d'un devis créé) y est inséré page
  par page, en images.

Lancer depuis la racine du dépôt :
    python outils/guide_pdf.py                                   → livret de toutes les fiches
    python outils/guide_pdf.py --titre "Créer un devis" --sortie creer-un-devis.pdf pas-a-pas/devis-creer-*.md
Les fiches sont données par rapport à docs/guide-utilisateur, dans l'ordre (motifs * acceptés). Sortie par défaut :
« Guide utilisateur NetPrint.pdf » dans le dossier Documents\\NetPrint - guides de l'utilisateur.

Il faut Chrome (ou Edge) pour l'impression, et PyMuPDF (fitz) pour les PDF joints. Le livret n'est pas versionné : on le
régénère après avoir rejoué les parcours du guide (tests/NetPrint.Parcours/LISEZMOI.md).
"""
import argparse
import datetime as dt
import html
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

import markdown

GUIDE = Path("docs/guide-utilisateur")
NAVIGATEURS = [
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    "google-chrome", "chromium", "msedge",
]
MOIS = ["janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre",
        "décembre"]

STYLE = """
@page {
  size: A4; margin: 18mm 16mm 18mm 16mm;
  @top-left { content: "NetPrint · __TITRE__"; font: 8.5pt "Segoe UI", sans-serif; color: #6b7280; }
  @top-right { content: "__DATE__"; font: 8.5pt "Segoe UI", sans-serif; color: #6b7280; }
  @bottom-right { content: "Page " counter(page) " / " counter(pages); font: 8.5pt "Segoe UI", sans-serif; color: #6b7280; }
}
@page :first { @top-left { content: none; } @top-right { content: none; } @bottom-right { content: none; } }
* { box-sizing: border-box; }
html { -webkit-print-color-adjust: exact; print-color-adjust: exact; }
body { font: 10.5pt/1.5 "Segoe UI", system-ui, sans-serif; color: #1f2937; margin: 0; }
a { color: #1d4ed8; text-decoration: none; }

.garde { height: 255mm; display: flex; flex-direction: column; justify-content: center; padding: 0 8mm;
  border-left: 6px solid #2563eb; }
.garde .surtitre { font-size: 11pt; letter-spacing: .02em; color: #2563eb; font-weight: 600; margin: 0 0 4mm; }
.garde h1 { font-size: 30pt; line-height: 1.15; margin: 0 0 6mm; color: #111827; border: 0; }
.garde .sous-titre { font-size: 13pt; color: #4b5563; margin: 0 0 18mm; max-width: 140mm; }
.garde .date { font-size: 10pt; color: #6b7280; }

.sommaire { break-before: page; }
.sommaire h2 { font-size: 17pt; margin: 0 0 6mm; }
.sommaire ol { padding-left: 0; list-style: none; counter-reset: fiche; }
.sommaire li { counter-increment: fiche; padding: 3mm 0; border-bottom: 1px solid #e5e7eb; display: flex; gap: 4mm; }
.sommaire li::before { content: counter(fiche); font-weight: 600; color: #2563eb; min-width: 7mm; }
.sommaire .genre { margin-left: auto; color: #6b7280; font-size: 9pt; white-space: nowrap; }

.fiche { break-before: page; }
.fiche > h1 { font-size: 19pt; line-height: 1.2; margin: 0 0 3mm; color: #111827; padding-bottom: 3mm;
  border-bottom: 2px solid #2563eb; }
.fiche .genre-fiche { font-size: 9pt; color: #2563eb; font-weight: 600; margin: 0 0 1mm; }
.fiche h2 { font-size: 13pt; margin: 6mm 0 2mm; color: #111827; break-after: avoid; }
.fiche h3 { font-size: 11pt; margin: 4mm 0 2mm; break-after: avoid; }
.etape { break-inside: avoid; margin: 0 0 5mm; }
.etape h2 { display: flex; gap: 3mm; align-items: baseline; }
.etape .numero { display: inline-flex; align-items: center; justify-content: center; width: 7mm; height: 7mm;
  border-radius: 50%; background: #2563eb; color: #fff; font-size: 10pt; flex: none; }
img { max-width: 100%; max-height: 120mm; display: block; margin: 2mm 0; border: 1px solid #d1d5db; border-radius: 4px; }
.page-pdf { break-before: page; text-align: center; }
.page-pdf img { max-height: 245mm; margin: 0 auto; box-shadow: 0 1px 4px rgba(0,0,0,.15); }
.page-pdf p { font-size: 9pt; color: #6b7280; margin: 0 0 2mm; }
table { border-collapse: collapse; width: 100%; font-size: 9pt; margin: 2mm 0 4mm; }
thead { display: table-header-group; }
tr { break-inside: avoid; }
th { background: #eef2ff; text-align: left; font-weight: 600; }
th, td { border: 1px solid #d1d5db; padding: 1.5mm 2mm; vertical-align: top; }
.fiche table th:first-child { width: 24%; }
code { font-family: Consolas, monospace; font-size: 9pt; background: #f3f4f6; padding: 0 1mm; border-radius: 2px; }
.admonition { border-left: 4px solid #2563eb; background: #eff6ff; padding: 2mm 4mm; margin: 3mm 0; break-inside: avoid; }
.admonition-title { font-weight: 600; margin: 0 0 1mm; }
ul, ol { padding-left: 6mm; }
li { margin: 0.5mm 0; }
"""


def date_du_jour():
    d = dt.date.today()
    return f"{d.day} {MOIS[d.month - 1]} {d.year}"


def fiches(motifs):
    trouvees = []
    for motif in motifs or ["pas-a-pas/*.md", "reference/*.md"]:
        liste = sorted(GUIDE.glob(motif))
        if not liste:
            sys.exit(f"Aucune fiche pour « {motif} » dans {GUIDE}")
        trouvees += [f for f in liste if f not in trouvees]
    return trouvees


def pages_pdf(pdf: Path, dossier: Path):
    """Pages d'un PDF joint, en images PNG (PyMuPDF)."""
    try:
        import fitz
    except ImportError:
        sys.exit("PyMuPDF manque pour insérer un PDF joint : pip install pymupdf")
    images = []
    with fitz.open(pdf) as doc:
        for i, page in enumerate(doc):
            image = dossier / f"{pdf.stem}-{i + 1}.png"
            page.get_pixmap(dpi=110).save(image)
            images.append(image)
    return images


def fiche_html(md: Path, temporaire: Path):
    texte = md.read_text(encoding="utf-8")
    texte = re.sub(r"<!--(?!\s*pdf:).*?-->\s*", "", texte, flags=re.S)   # en-tête « généré » (garder les marques pdf)
    titre = re.search(r"^# (.+)$", texte, flags=re.M).group(1).strip()
    genre = "Pas à pas" if md.parent.name == "pas-a-pas" else "Référence de l'écran"

    def pdf_joint(m):
        pdf = (md.parent / m.group(1).strip()).resolve()
        if not pdf.exists():
            return f"\n\n*PDF joint introuvable : {pdf.name}*\n\n"
        blocs = [f'<div class="page-pdf"><p>{html.escape(pdf.name)} · page {i + 1}</p><img src="{img.as_uri()}"></div>'
                 for i, img in enumerate(pages_pdf(pdf, temporaire))]
        return "\n\n" + "\n".join(blocs) + "\n\n"

    texte = re.sub(r"<!--\s*pdf:\s*(.+?)\s*-->", pdf_joint, texte)
    corps = markdown.markdown(texte, extensions=["tables", "admonition", "attr_list", "md_in_html", "sane_lists"])
    # Images : chemins relatifs à la fiche → adresses de fichiers
    corps = re.sub(r'<img([^>]*?) src="(?!file:|https?:)([^"]+)"',
                   lambda m: f'<img{m.group(1)} src="{(md.parent / m.group(2)).resolve().as_uri()}"', corps)
    # Une étape (« ## 3. Titre ») et ce qui la suit jusqu'au titre suivant : un bloc insécable
    morceaux = re.split(r"(?=<h2[ >])", corps)
    sortie = []
    for m in morceaux:
        etape = re.match(r"<h2([^>]*)>(\d+)\.\s*(.*?)</h2>", m, flags=re.S)
        if etape:
            reste = m[etape.end():]
            # une étape suivie de pages de PDF : seules les pages vont sur des pages nouvelles
            pdf = reste.find('<div class="page-pdf"')
            debut, fin = (reste, "") if pdf < 0 else (reste[:pdf], reste[pdf:])
            sortie.append(f'<section class="etape"><h2{etape.group(1)}><span class="numero">{etape.group(2)}</span>'
                          f'<span>{etape.group(3)}</span></h2>{debut}</section>{fin}')
        else:
            sortie.append(m)
    ancre = md.stem
    corps = "".join(sortie).replace("<h1>", f'<p class="genre-fiche">{genre}</p><h1 id="{ancre}">', 1)
    return titre, genre, ancre, f'<article class="fiche">{corps}</article>'


def imprimer(source: Path, sortie: Path):
    navigateur = next((n for n in NAVIGATEURS if Path(n).exists() or shutil.which(n)), None)
    if navigateur is None:
        sys.exit("Chrome ou Edge introuvable pour l'impression en PDF.")
    sortie.parent.mkdir(parents=True, exist_ok=True)
    subprocess.run([navigateur, "--headless=new", "--disable-gpu", "--no-pdf-header-footer",
                    "--allow-file-access-from-files", f"--print-to-pdf={sortie}", source.as_uri()],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=180)


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("fiches", nargs="*", help="fiches, relatives à docs/guide-utilisateur (défaut : toutes)")
    p.add_argument("--titre", default="Guide utilisateur")
    p.add_argument("--sous-titre", default="Fiches pas à pas et référence des écrans, produites par l'application.")
    p.add_argument("--sortie", default=None, help="fichier PDF (défaut : Documents\\NetPrint - guides\\<titre>.pdf)")
    a = p.parse_args()

    sortie = Path(a.sortie) if a.sortie else Path.home() / "Documents" / "NetPrint - guides" / f"{a.titre}.pdf"
    with tempfile.TemporaryDirectory() as t:
        temporaire = Path(t)
        rendus = [fiche_html(f, temporaire) for f in fiches(a.fiches)]
        sommaire = "".join(f'<li><a href="#{ancre}">{html.escape(titre)}</a><span class="genre">{genre}</span></li>'
                           for titre, genre, ancre, _ in rendus)
        date = date_du_jour()
        document = f"""<!doctype html><html lang="fr"><head><meta charset="utf-8"><title>{html.escape(a.titre)}</title>
<style>{STYLE.replace("__TITRE__", a.titre.replace('"', "'")).replace("__DATE__", date)}</style></head><body>
<section class="garde"><p class="surtitre">NetPrint SaaS · Guide utilisateur</p><h1>{html.escape(a.titre)}</h1>
<p class="sous-titre">{html.escape(a.sous_titre)}</p><p class="date">{date}</p></section>
<section class="sommaire"><h2>Sommaire</h2><ol>{sommaire}</ol></section>
{"".join(r[3] for r in rendus)}
</body></html>"""
        source = temporaire / "livret.html"
        source.write_text(document, encoding="utf-8")
        imprimer(source, sortie.resolve())
    print(f"{len(rendus)} fiche(s) : {sortie}")


if __name__ == "__main__":
    main()
