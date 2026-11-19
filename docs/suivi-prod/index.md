# Suivi de prod

Où en est le projet, ce qui a été fait, ce qui reste à faire, **module par module**.

| Je veux… | Aller à |
| --- | --- |
| La vue d'ensemble, module par module | [Avancement](../avancement.md) (mis à jour à la main, chaque semaine) |
| Les décisions prises | [Synthèse et décisions](../decisions.md) |
| Tout ce qui a été fusionné, tous modules confondus | [Journal complet](../journal.md) |
| Tout ce qui reste à faire, tous modules confondus | [Reste à faire](../points-en-attente.md) |

## Par module

| Module | Ce qui a été fait | Ce qui reste à faire |
| --- | --- | --- |
| Portail et interface | [Journal](journal/portail.md) | [Reste à faire](a-faire/portail.md) |
| Ventes | [Journal](journal/ventes.md) | [Reste à faire](a-faire/ventes.md) |
| Production | [Journal](journal/production.md) | [Reste à faire](a-faire/production.md) |
| Logistique | [Journal](journal/logistique.md) | [Reste à faire](a-faire/logistique.md) |
| Facturation | [Journal](journal/facturation.md) | [Reste à faire](a-faire/facturation.md) |
| Commun (Socle, Noyau, documentation) | [Journal](journal/commun.md) | [Reste à faire](a-faire/commun.md) |

Les comptes rendus des lots (ce qui a été analysé, décidé et livré à chaque étape) sont rangés sous chaque module dans
le menu.

## Comment ces pages sont tenues

- **Journal** : généré à partir de l'historique Git par `outils/journal.py`, à chaque fusion dans `main`. Ne pas le
  modifier à la main. Une fusion est rangée dans un module d'après le nom de sa branche (`ventes/…`, `production/…`,
  `correctif/devis-…` → Ventes…) ; ce qui ne se range nulle part va dans « Commun ». D'où l'intérêt de bien nommer les
  branches.
- **Reste à faire** : tenu à la main. On ajoute chaque nouveau point dans la page de son module, on raye ce qui est fait.
- **Avancement** : relu et mis à jour à la fin de chaque semaine ou de chaque lot.
