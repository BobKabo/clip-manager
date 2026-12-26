# Feedback-Zwischenstelle

Clippy schickt Feedback nicht direkt an Discord, sondern an dieses kleine Programm bei Cloudflare. Erst dort kommt der
geheime Webhook-Link dazu. Er steht also weder in der exe noch hier im Repo.

## Einrichten (einmal, etwa 5 Minuten, kostenlos)

**Den Webhook-Link nie in einen Chat, ein Issue oder diese Dateien schreiben.** Er kommt nur in Schritt 5 bei Cloudflare rein.

1. Auf <https://dash.cloudflare.com/sign-up> ein kostenloses Konto anlegen und die E-Mail bestätigen.
2. Links auf **Workers & Pages** (manchmal unter „Compute“), dann **Create application** → **Create Worker**.
   Name: `clippy-feedback`, dann **Deploy**.
3. **Edit code** öffnen, alles löschen, den ganzen Inhalt von [`worker.js`](worker.js) einfügen und oben rechts auf **Deploy**.
   Zum Kopieren auf GitHub bei der Datei auf **Raw** gehen, dann Strg+A und Strg+C. Aus anderen Vorschauen kopiert ging der Text schon kaputt.
4. Datenbank für den Spam-Schutz: im Menü links **D1 SQL database** (unter „Storage & databases“) → **Create Database**, Name `clippy-feedback`,
   **Create**. Dann beim Worker: **Bindings** → **Add binding** → **D1 database**, Variable name `DB`, die Datenbank auswählen und hinzufügen.
   Die Tabelle legt der Worker selbst an.
5. Zurück beim Worker: **Settings** → **Variables and Secrets** → **Add**. Typ **Secret**, Name `WEBHOOK`,
   bei Value den Webhook-Link aus Discord einfügen, dann **Deploy**.
   (In Discord: Channel-Einstellungen → Integrationen → Webhooks → Neuer Webhook → Webhook-URL kopieren.)
6. Die Adresse des Workers (`https://clippy-feedback.….workers.dev`) im Browser öffnen. Da muss stehen:
   „Clippy-Feedback ist eingerichtet, der Spam-Schutz ist an.“

Diese Adresse ist nicht geheim. Sie steht in Clippy unter `FeedbackSender.Endpoint`
(`src/ClipManager.Core/Feedback/FeedbackSender.cs`).

## Was es kann und was nicht

- Niemand sieht den Link, auch nicht über die Adresse, Fehlermeldungen oder das Cloudflare-Dashboard.
- Es nimmt nur Wunsch/Fehler/Lob mit Text, bis zu 3 JPEG-Bildern und Log an und baut die Discord-Nachricht selbst.
- Spam-Schutz: pro Internet-Anschluss höchstens 3 Nachrichten in 10 Minuten und 10 am Tag, von allen zusammen höchstens 30 in der
  Stunde und 100 am Tag. Gezählt wird in der Datenbank, also weltweit gemeinsam, auch bei gleichzeitigen Anfragen. Ohne Datenbank
  geht nichts raus. Gespeichert wird nur ein Kürzel des Anschlusses (kein Klartext), ist es älter als ein Tag, löscht es die nächste Nachricht.
- Was bleibt: Wer viele Anschlüsse hat, kann das Tageslimit für alle vollmachen, mehr als 100 Nachrichten am Tag kommen aber nie an.
  Notbremse: Webhook in Discord löschen oder das Secret entfernen, dann ist sofort Ruhe.

## Testen

`node --test` in diesem Ordner (läuft auch bei jedem Build). Nach einer Änderung an `worker.js` Schritt 3 wiederholen,
das passiert nicht von selbst.
