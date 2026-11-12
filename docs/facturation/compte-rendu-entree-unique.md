# Facturation : une seule entrée (12/11/2026)

Décision de Julien : une seule entrée « Facturation » à l'accueil, dans le menu et dans le bandeau des modules ouverts.

- `FacturationModule.cs` : une seule `DescriptionModule` (code `FACTURATION`, nom « Facturation », URL `/facturation/factures`,
  ordre 7). Les entrées `FACTURATION-AUTO` et `FACTURATION-COMPTA` sont supprimées. Toutes les adresses `/facturation/…` se
  rattachent à cette entrée par leur premier segment (`MainLayout.TrouverModule`) : le bandeau garde la dernière adresse vue.
- `Ecrans/OngletsFacturation.razor` (nouveau) : onglets Factures, Facturation automatique, Envoi, Comptabilisation, en tête des
  six pages du module (liste, fiche, saisie, automatique, envoi, comptabilisation). Factures reste actif sur la fiche et la saisie.
- L'envoi (manuel et automatique, droit PCFACAUTO) a désormais un accès direct ; avant, il ne s'ouvrait que depuis une facture.
- Les droits restent vérifiés par chaque écran (FAC210, PCFACAUTO, édition définitive) ; les onglets ne sont pas masqués.
- `facturation.css` : style `.onglets-facturation` (même dessin que `.onglets`, en liens).
- Aucune URL ne change : les liens depuis la fiche BL, la fiche client et la recherche restent valables.
