<!-- SPDX-License-Identifier: EUPL-1.2 -->
# PLAN-001 : Recette

> Numéro réservé, hors numérotation dense : la liste de tout ce qui a été demandé et n'est pas encore terminé
> (demandes, décisions à appliquer, lots, vérifications), chacun avec son état. Un point fait garde sa preuve
> jusqu'à ce que le propriétaire le clôture ; les points clôturés partent dans `archive/PLAN-001-recette-fait.md`.
> États : `[ ]` à faire, `[~]` en cours, `[x]` fait avec sa preuve, `[!]` bloqué avec la raison.
> Dernière mise à jour : 2026-12-11.

## Recette

| # | Point | État | Preuve ou raison |
|---|---|---|---|
| 1 | Chiffrement et ouverture des PDF chiffrés dans un navigateur (WebAssembly) : AES et MD5 écrits dans le paquet, utilisés quand la plateforme ne les fournit pas ; test d'aller-retour forcé sur l'implémentation interne ; preuve dans un vrai navigateur. | [x] | e9e7dd3 (fusion 98d4785) : AES, MD5, SHA-2 et table de décompositions de compatibilité internes, utilisés quand le navigateur ne les fournit pas ; 98 tests ciblés verts en net10.0 et net11.0 (vecteurs connus, équivalence avec la plateforme, aller-retour forcé sur l'implémentation interne) ; vraie application Blazor WebAssembly dans Chromium : PDF de 3 pages chiffré puis rouvert avec le mot de passe utilisateur, propriétaire et des mots de passe Unicode, mauvais mot de passe refusé (`RESULT: PASS`). Lecture par un lecteur externe non vérifiée. |
| 2 | PDF vers Word, Markdown et HTML sans OCR : texte, paragraphes, tableaux simples, images ; pages scannées signalées ; point d'extension pour une reconnaissance de texte fournie par l'appelant. | [x] | 28c9c34 et b88eeb6 (fusion 0f72cc2) : `PdfToWord`, `PdfToMarkdown`, `PdfToHtml`, `PdfWordOptions.TextRecognizer`, `ScannedPages`, `RecognizedPages` ; 165 tests ciblés verts en net10.0 et net11.0 (texte, styles, tableaux, page scannée signalée, texte reconnu placé). |
| 3 | Formulaires : format des champs (date avec motif, heure, nombre, pourcentage, spécial) lu et écrit ; remplissage typé puis aplatissement ; ajout d'un champ de signature vide. | [x] | 66ef629 : `PdfFormField.Format`, `PdfForm.SetFormat`, `PdfFieldValue.Date/Number`, `PdfForm.AddSignatureField`, `PdfSignatureOptions.FieldName` ; compilation sans avertissement et 138 tests ciblés verts sur develop fusionné (7b7dc52), dont la date 11/12/2026 lue dans le texte de la page après aplatissement et la signature valide dans le champ ajouté. |
| 4 | Édition : texte à une position, tampon image, filigrane, caviardage par correspondance de texte (contenu retiré) ; informations du document (titre, auteur...) aux conversions vers PDF sans imposer le producteur. | [x] | 50ff27a et d0b36a7 : `PdfStamper.AddText/StampImage/Watermark`, `PdfRedactor.FindText/RedactText`, `Information` sur les options de conversion ; mêmes 138 tests verts sur 7b7dc52 (texte retiré du texte extrait, Info et XMP identiques en PDF/A). |
- [ ] D16-29 la plateforme d analyse note securite C (5347 : 120 constats, 56 Medium, 64 Low ; 48 cycles d'architecture, complexite, couverture, opengrep md5/ecb/regex/html-raw, 1 gitleaks de test) : viser A.
