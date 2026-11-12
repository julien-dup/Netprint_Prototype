# NetPrint SaaS — documentation du prototype

Reconstruction de NetPrint en une application Blazor .NET 10, module par module. Cette documentation est celle du dépôt `Netprint_Prototype` : elle se lit directement sur GitHub, ou sous forme de site (voir plus bas).

| Je veux… | Aller à |
| --- | --- |
| Savoir où en est le projet | [Avancement](avancement.md) |
| Voir ce qui a été fusionné, semaine par semaine | [Journal de bord](journal.md) (généré automatiquement) |
| Savoir ce qui reste à décider ou à faire | [Points en attente](points-en-attente.md) |
| Connaître les décisions prises | [Synthèse et décisions](decisions.md) |
| Démarrer sur le projet | [README du dépôt](https://github.com/axilog-net/Netprint_Prototype#readme) |
| Déployer en recette | [Déploiement en recette](deploiement-recette.md) |

## Règles de la documentation

- La doc vit dans le dépôt : une fonctionnalité et sa doc arrivent dans la même demande de fusion.
- Chaque lot important a son compte rendu (`compte-rendu-*.md`), chaque module son analyse (`*-analyse.md`).
- `journal.md` est produit par `outils/journal.py` : ne pas le modifier à la main.

## Le site de documentation

À chaque fusion dans `main`, GitHub Actions construit le site (MkDocs Material) et le met à disposition dans l'onglet **Actions** (artefact `site-documentation`), à copier sur le serveur web de recette.

En local :

```
pip install "mkdocs<2" mkdocs-material
python outils/journal.py
mkdocs serve
```

puis ouvrir http://127.0.0.1:8000.
