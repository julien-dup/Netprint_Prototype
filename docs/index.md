# NetPrint SaaS — documentation du prototype

Reconstruction de NetPrint en une application Blazor .NET 10, module par module. Cette documentation est celle du dépôt `Netprint_Prototype` : elle se lit directement sur GitHub, ou sous forme de site (voir plus bas).

La documentation a trois parties, chacune découpée **par module** (Portail, Ventes, Production, Logistique, Facturation) :

| Partie | Pour qui | Contenu |
| --- | --- | --- |
| [Guide technique](guide-technique/index.md) | les développeurs | comment le code est construit : fondations communes, puis chaque module ; analyses et fiches de rétro-documentation |
| [Guide utilisateur](guide-utilisateur/index.md) | les utilisateurs et la recette | à quoi sert chaque module, comment s'en servir |
| [Suivi de prod](suivi-prod/index.md) | l'équipe projet | avancement, décisions, historique des fusions, reste à faire, comptes rendus des lots |

| Je veux… | Aller à |
| --- | --- |
| Savoir où en est le projet | [Avancement](avancement.md) |
| Voir ce qui a été fusionné, semaine par semaine | [Journal complet](journal.md), ou celui d'un module dans [Suivi de prod](suivi-prod/index.md) |
| Savoir ce qui reste à décider ou à faire | [Reste à faire](points-en-attente.md), par module |
| Connaître les décisions prises | [Synthèse et décisions](decisions.md) |
| Démarrer sur le projet | [README du dépôt](https://github.com/axilog-net/Netprint_Prototype#readme), puis le [Guide technique](guide-technique/index.md) |
| Déployer en recette | [Déploiement en recette](deploiement-recette.md) |

## Règles de la documentation

- La doc vit dans le dépôt : une fonctionnalité et sa doc arrivent dans la même demande de fusion.
- Chaque lot important a son compte rendu (`compte-rendu-*.md`), chaque module son analyse (`*-analyse.md`).
- Un nouveau point en attente va dans la page « Reste à faire » de son module (`docs/suivi-prod/a-faire/`).
- `journal.md` et les journaux par module (`docs/suivi-prod/journal/`) sont produits par `outils/journal.py` : ne pas les modifier à la main.
- Une page ajoutée doit aussi être ajoutée au menu (`nav` de `mkdocs.yml`), dans la bonne partie et sous le bon module.

## Le site de documentation

À chaque fusion dans `main`, GitHub Actions construit le site (MkDocs Material) et le met à disposition dans l'onglet **Actions** (artefact `site-documentation`), à copier dans `C:\SAAS\Documentation` sur la VM de recette (application IIS `/documentation`).

En local (Python nécessaire) :

```
py -m pip install "mkdocs<2" mkdocs-material
py outils/journal.py
py -m mkdocs serve
```

puis ouvrir http://127.0.0.1:8000.
