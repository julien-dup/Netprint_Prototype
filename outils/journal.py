"""Génère docs/journal.md à partir de l'historique Git.

- une section par semaine (la plus récente en haut) ;
- pour chaque demande de fusion : n°, branche, auteur et commits qu'elle a apportés ;
- en tête : les branches pas encore fusionnées dans main.

Génère aussi une page par module dans docs/suivi-prod/journal/ (portail, ventes, production, logistique, facturation,
commun) : chaque fusion y est rangée d'après le nom de sa branche (MODULE_DE_BRANCHE).

Lancer depuis la racine du dépôt :  python outils/journal.py
Il faut l'historique complet (git fetch --unshallow, ou fetch-depth: 0 dans GitHub Actions).
Le dépôt de référence est « origin » ; sur un poste où axilog-net a un autre nom de remote :
    python outils/journal.py second/main
"""
import datetime as dt
import re
import subprocess
import sys
from collections import defaultdict
from pathlib import Path

REFERENCE = sys.argv[1] if len(sys.argv) > 1 else "origin/main"
REMOTE = REFERENCE.split("/")[0]
SORTIE = Path("docs/journal.md")
DOSSIER_MODULES = Path("docs/suivi-prod/journal")

# Modules du suivi : clé = nom du fichier, valeur = titre de la page
MODULES = {
    "portail": "Portail et interface",
    "ventes": "Ventes",
    "production": "Production",
    "logistique": "Logistique",
    "facturation": "Facturation",
    "commun": "Commun (Socle, Noyau, documentation)",
}

# Premier segment de la branche -> module
PREFIXES = {
    "ventes": "ventes", "commandes": "ventes",
    "production": "production", "atelier": "production",
    "logistique": "logistique",
    "facturation": "facturation",
    "portail": "portail", "web": "portail",
    "noyau": "commun", "socle": "commun", "docs": "commun", "doc": "commun", "outils": "commun",
}

# Branches « correctif/… » : mots du sujet -> module (le premier trouvé l'emporte)
MOTS_CORRECTIF = [
    (("devis", "proforma", "decomposition", "commande", "article", "client", "produit", "offre"), "ventes"),
    (("dossier", "production", "of-"), "production"),
    (("bl-", "opr", "prebl", "livraison", "logistique"), "logistique"),
    (("factur",), "facturation"),
    (("portail", "connexion", "accueil", "unslop"), "portail"),
]


def module_de_branche(branche: str) -> str:
    """Module d'une branche (« ventes/offre-o5 » -> ventes ; « correctif/devis-papier » -> ventes) ; sinon commun."""
    segments = branche.split("/")
    premier = segments[0]
    if premier in PREFIXES:
        return PREFIXES[premier]
    if premier == "correctif" and len(segments) > 1:
        sujet = segments[1].lower() + "-"
        for mots, module in MOTS_CORRECTIF:
            if any(m in sujet for m in mots):
                return module
    return "commun"
SEP = "\x1f"

# Comptes GitHub / Git -> nom affiché
NOMS = {
    "axilogDavid": "David",
    "David Leloup": "David",
    "julien-dup": "Julien",
}


def git(*args: str) -> str:
    return subprocess.run(["git", *args], capture_output=True, text=True, check=True,
                          encoding="utf-8").stdout


def nom(auteur: str) -> str:
    return NOMS.get(auteur, auteur)


def commits(*intervalle: str) -> list[tuple[str, str, str]]:
    sortie = git("log", *intervalle, "--no-merges", "--reverse",
                 f"--format=%ad{SEP}%an{SEP}%s", "--date=short")
    return [tuple(l.split(SEP)) for l in sortie.splitlines() if l]


def lundi(date: str) -> dt.date:
    d = dt.date.fromisoformat(date)
    return d - dt.timedelta(days=d.weekday())


def main() -> None:
    lignes = ["# Journal de bord", "",
              "_Page générée par `outils/journal.py` à partir de l'historique Git : ne pas la modifier à la main._", ""]

    # Branches en cours
    en_cours = []
    for ref in git("for-each-ref", f"refs/remotes/{REMOTE}", "--format=%(refname:short)").split():
        if ref in (REFERENCE, f"{REMOTE}/HEAD", REMOTE):
            continue
        apports = commits(f"{REFERENCE}..{ref}")
        if apports:
            en_cours.append((ref.removeprefix(f"{REMOTE}/"), apports))

    # Fusions dans main, par semaine : (lundi, texte, module)
    entrees: list[tuple[dt.date, str, str]] = []
    fusions = git("log", REFERENCE, "--first-parent", "--merges",
                  f"--format=%H{SEP}%ad{SEP}%s", "--date=short").splitlines()
    for ligne in fusions:
        sha, date, sujet = ligne.split(SEP)
        m = re.search(r"#(\d+) from [^/]+/(\S+)", sujet)
        titre = f"#{m.group(1)} `{m.group(2)}`" if m else sujet
        module = module_de_branche(m.group(2)) if m else "commun"
        apports = commits(f"{sha}^1..{sha}^2")
        auteurs = ", ".join(sorted({nom(a) for _, a, _ in apports})) or "?"
        bloc = [f"- **{date}** · {titre} — {auteurs}"]
        bloc += [f"    - {s}" for _, _, s in apports]
        entrees.append((lundi(date), "\n".join(bloc), module))

    # Commits directs sur main (avant la règle « une tâche = une branche »)
    for date, auteur, sujet in commits(REFERENCE, "--first-parent"):
        entrees.append((lundi(date), f"- **{date}** · {sujet} — {nom(auteur)} _(commit direct)_", "commun"))

    # Page globale
    SORTIE.write_text("\n".join(lignes + rendu(en_cours, entrees)), encoding="utf-8")
    print(f"{SORTIE} : {len(fusions)} fusions, {len(en_cours)} branche(s) en cours")

    # Une page par module
    DOSSIER_MODULES.mkdir(parents=True, exist_ok=True)
    for module, titre in MODULES.items():
        tete = [f"# Journal — {titre}", "",
                "_Page générée par `outils/journal.py` à partir de l'historique Git : ne pas la modifier à la main. "
                "Les fusions sont rangées d'après le nom de leur branche ; tout ce qui n'est pas rangé est dans « Commun »._", ""]
        branches = [(b, a) for b, a in en_cours if module_de_branche(b) == module]
        miennes = [e for e in entrees if e[2] == module]
        (DOSSIER_MODULES / f"{module}.md").write_text("\n".join(tete + rendu(branches, miennes)), encoding="utf-8")
        print(f"  {module} : {len(miennes)} fusion(s)")


def rendu(en_cours: list, entrees: list) -> list[str]:
    lignes = ["## Branches en cours (pas encore fusionnées)", ""]
    if en_cours:
        for branche, apports in sorted(en_cours, key=lambda b: b[1][-1][0], reverse=True):
            auteurs = ", ".join(sorted({nom(a) for _, a, _ in apports}))
            lignes.append(f"- **`{branche}`** — {auteurs}, {len(apports)} commit(s), dernier le {apports[-1][0]}")
            for date, _, sujet in apports:
                lignes.append(f"    - {date} · {sujet}")
    else:
        lignes.append("Aucune.")
    lignes.append("")

    semaines: dict[dt.date, list[str]] = defaultdict(list)
    for debut, texte, _ in entrees:
        semaines[debut].append(texte)
    for debut in sorted(semaines, reverse=True):
        fin = debut + dt.timedelta(days=6)
        lignes += [f"## Semaine du {debut:%d/%m} au {fin:%d/%m/%Y}", ""]
        lignes += sorted(semaines[debut], reverse=True)
        lignes.append("")
    return lignes


if __name__ == "__main__":
    main()
