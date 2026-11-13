"""Génère docs/journal.md à partir de l'historique Git.

- une section par semaine (la plus récente en haut) ;
- pour chaque demande de fusion : n°, branche, auteur et commits qu'elle a apportés ;
- en tête : les branches pas encore fusionnées dans main.

Lancer depuis la racine du dépôt :  python outils/journal.py
Il faut l'historique complet (git fetch --unshallow, ou fetch-depth: 0 dans GitHub Actions).
"""
import datetime as dt
import re
import subprocess
from collections import defaultdict
from pathlib import Path

REFERENCE = "origin/main"
SORTIE = Path("docs/journal.md")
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
    for ref in git("for-each-ref", "refs/remotes/origin", "--format=%(refname:short)").split():
        if ref in (REFERENCE, "origin/HEAD", "origin"):
            continue
        apports = commits(f"{REFERENCE}..{ref}")
        if apports:
            en_cours.append((ref.removeprefix("origin/"), apports))
    lignes += ["## Branches en cours (pas encore fusionnées)", ""]
    if en_cours:
        for branche, apports in sorted(en_cours, key=lambda b: b[1][-1][0], reverse=True):
            auteurs = ", ".join(sorted({nom(a) for _, a, _ in apports}))
            lignes.append(f"- **`{branche}`** — {auteurs}, {len(apports)} commit(s), dernier le {apports[-1][0]}")
            for date, _, sujet in apports:
                lignes.append(f"    - {date} · {sujet}")
    else:
        lignes.append("Aucune.")
    lignes.append("")

    # Fusions dans main, par semaine
    semaines: dict[dt.date, list[str]] = defaultdict(list)
    fusions = git("log", REFERENCE, "--first-parent", "--merges",
                  f"--format=%H{SEP}%ad{SEP}%s", "--date=short").splitlines()
    for ligne in fusions:
        sha, date, sujet = ligne.split(SEP)
        m = re.search(r"#(\d+) from [^/]+/(\S+)", sujet)
        titre = f"#{m.group(1)} `{m.group(2)}`" if m else sujet
        apports = commits(f"{sha}^1..{sha}^2")
        auteurs = ", ".join(sorted({nom(a) for _, a, _ in apports})) or "?"
        bloc = [f"- **{date}** · {titre} — {auteurs}"]
        bloc += [f"    - {s}" for _, _, s in apports]
        semaines[lundi(date)].append("\n".join(bloc))

    # Commits directs sur main (avant la règle « une tâche = une branche »)
    for date, auteur, sujet in commits(REFERENCE, "--first-parent"):
        semaines[lundi(date)].append(f"- **{date}** · {sujet} — {nom(auteur)} _(commit direct)_")

    for debut in sorted(semaines, reverse=True):
        fin = debut + dt.timedelta(days=6)
        lignes += [f"## Semaine du {debut:%d/%m} au {fin:%d/%m/%Y}", ""]
        lignes += sorted(semaines[debut], reverse=True)
        lignes.append("")

    SORTIE.write_text("\n".join(lignes), encoding="utf-8")
    print(f"{SORTIE} : {len(fusions)} fusions, {len(en_cours)} branche(s) en cours")


if __name__ == "__main__":
    main()
