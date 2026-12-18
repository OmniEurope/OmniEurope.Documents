<!-- SPDX-License-Identifier: EUPL-1.2 -->
# PLAN-001 : Recette

> Numéro réservé, hors numérotation dense : la liste de tout ce qui a été demandé et n'est pas encore terminé
> (demandes, décisions à appliquer, lots, vérifications), chacun avec son état. Un point fait garde sa preuve
> jusqu'à ce que le propriétaire le clôture ; les points clôturés partent dans `archive/PLAN-001-recette-fait.md`.
> États : `[ ]` à faire, `[~]` en cours, `[x]` fait avec sa preuve, `[!]` bloqué avec la raison.
> Dernière mise à jour : 2026-12-18 (nettoyage : les points clôturés sont dans `archive/PLAN-001-recette-fait.md`). États aussi : `[?]` décision de l'utilisateur attendue.

## Recette

- [~] D16-29 Security analysis grade C (120 findings, 56 Medium, 64 Low): aim for A. Done and archived: D16-29a, D16-29b, D16-29c, D19-dc19 and the reachable part of D16-29d and D18-dc18 (merges 30d2ce4, od30, od31, eb015e3). Remaining: D16-29d-rest, D18-COV, D18-GA.
- [!] D16-29d-rest Architecture cycles left after od30, od31 and dc18 (analyzer on `src/`: 37 findings before, 4 after): `XlsxCell`/`XlsxWorkbook`/`XlsxWorksheet`, `PdfDocument`/`PdfPage`, `HtmlNode`/`HtmlElement`, and the namespace cycles `Pdf`/`Pdf.Text`, `Word`/`Word.Editing`; all are carried by the public API, so breaking them moves or retypes a public type. Blocked by the owner decision D18-GA (see `.claude/decisions.md` 2026-12-17: no public API break now, to be reviewed with a major version).
- [ ] D18-COV (merged with D16-29e and D17-GA) Confirm on the platform what the local measures show: line coverage 97.73 % (threshold 80 %), jscpd 0.48 % duplication with the platform settings (threshold A 3 %), complexity 0 methods above 15, gitleaks and the two opengrep rules fixed. The coverage finding comes from an empty Windows CI coverage (8.3 short temp path) followed by a Windows re-measure under the threshold. Action (production pipeline): once the platform pipelines are pinned to the fixed templates, push `develop`, rerun ci and quality (and security) and record the new grade. D17-GA lots A and B (test and `src` duplicates) are superseded by the od29 and od30 jscpd results (archived under D16-29e); to verify on the rescan.
- [?] D18-GA (merged with D16-29f) Grade A: the opengrep rules `weak-hash-md5` and `ecb-mode` (`PlatformCrypto.cs`, 2 Medium) flag MD5 and AES-ECB, which the PDF standard encryption (old revisions) imposes; no code fix without breaking reading and writing of encrypted PDFs. Choose (a) a reasoned exception for MD5/ECB only on the platform side (recommended), (b) a major version breaking the 4 public API cycles, or (c) reasoned exceptions for the 4 cycles too.
- [x] D18-DOC (2026-12-18) 4 cycles d'API publique casses en 1.4.0 (decision utilisateur, version mineure) : fusionne c95feab (wt/dc18, verifie PASS opus : harnais d'architecture 0 violation, ylaunch -c -s 6933/0, couverture 97,45 %, CRAP OK, API publique comparee par reflexion = CHANGELOG). Non publie.
- [x] D18-DOC2 (DONE, merged; verifier PASS: public API of 1.3.1 vs worktree compared by reflection, every break documented; Release build 0 warnings; ylaunch -c 6933/0) Suites dc18 : CHANGELOG a completer (les membres d'extension exigent C# 14 cote appelant ; les requetes Html exigent `using OmniEurope.Documents.Html`) ; commentaire orphelin au-dessus de `WordToPdf.Convert` (code parti dans `Paginator.Paginate`) et ligne vide parasite ; ordre des using dans PublicApiCoherenceTests.
- [ ] D18-DOC2b CHANGELOG PDF bullet: say "recompile against 1.4.0" (PdfPage.Letters/Images/Text became C# 14 extension members, binary break).
- [ ] D18-DOC3 Publier 1.4.0 puis adapter les consommateurs (using Pdf.Text / Excel.Values / Word ; plus de PdfPage.Document, XlsxCell.Worksheet, XlsxWorksheet.Workbook) : Atlas, AtlasTest, Astranya, Pronoia, Lexaidos (tests).
- [?] D18-PRIV Le registre local des decisions (dossier d outils local) est suivi dans ce depot PUBLIC (GitHub, develop et main) : le retirer du suivi git (git rm --cached, fichier garde en local et exclu) ? Suppression dans le depot public : attend l'accord de l'utilisateur.

