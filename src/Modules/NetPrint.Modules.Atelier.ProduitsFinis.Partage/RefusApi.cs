namespace NetPrint.Modules.Atelier.ProduitsFinis.Partage;

// Corps d'une réponse 400 de l'API de l'atelier : refus métier et unité en cause (vide si aucune)
public sealed record RefusApi(string Message, string Sscc = "");
