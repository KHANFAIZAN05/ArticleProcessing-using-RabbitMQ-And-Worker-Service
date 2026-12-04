# Article Studio

Article Studio is a .NET 10 Blazor Web App using interactive server rendering and native Razor controls styled after shadcn/ui. It does not require React or npm.

## Run locally

1. From the repository root, run `dotnet run --project Src/ArticleProcessing.UI` and open `http://localhost:5094`. The list and detail pages require the API and the migrated SQL Server database.
2. To submit a real article, start RabbitMQ and the ArticleProcessing API with its `http` launch profile (default `http://localhost:5093`). Start SQL Server and the Worker to save queued articles.
3. Select **Add article** in the sidebar. **Article queued** means the API accepted it. **Article saved** appears in the header bell only once the API confirms the save. The catalog shows persisted rows only. If verification times out, the UI does not issue a save notification or resubmit the article.

Set `ArticleApi__BaseUrl` on the UI host to use a different API origin.

For save confirmation, editing, and deleting, set `ConnectionStrings__ArticleDb` on the **Web API host**, not the UI. Point it to the same database as the Worker, using credentials with read access and permission to update article titles and bodies and delete article rows. Do not commit the connection string. The Web API uses standard .NET publishing.

Blazor checks `GET /articles/{id}/save-status` on the Web API. It returns `204` when the row exists, `404` when the save is not yet visible, and `503` when no database connection is configured. Submissions still queue without this setting, but their saves cannot be confirmed.

The UI reads through `GET /articles` and `GET /articles/{id}`. The list accepts `search`, `status`, `sort`, `page`, and `pageSize`; search matches titles or bodies using the database collation. Save checks continue between pages, but refreshing resets the session notification history. Durable notifications and SignalR push remain separate API work.

## Editing articles

Apply the `AddArticleRowVersion` migration before running the updated API or Worker. Open an article and select **Edit article**. Edits save through the API immediately; new articles still go through the queue. The API requires the article's current `ETag` in `If-Match` and rejects stale edits with `412 Precondition Failed`. The editor keeps the draft when this happens.

To remove a saved article, select **Delete** on its detail page and confirm **Delete permanently**. There is no undo. `DELETE /articles/{id}` requires the current `ETag` in `If-Match`; if the article has changed, reload it before confirming again.

## Operational settings

Set these in the relevant host's `appsettings.json`, or override them with environment variables using `__` between section names and keys. Keep production credentials outside committed files.

| Host | Settings |
| --- | --- |
| API | `ConnectionStrings:ArticleDb`, `RabbitMq`, `SqlRetry`, `ArticleCatalog` |
| Worker | `ConnectionStrings`, `RabbitMq`, `SqlRetry`, `ArticleWorker` |
| UI | `ArticleApi` (base URL, request timeout and save polling), `ArticleCatalog` (page sizes and search length) |

Set UI page sizes and search length within the API's limits. Only the API and Worker use database connections.

## Fonts

Copy `MuseoSansCyrl-500.ttf` and `MuseoSansCyrl-700.ttf` into this project's `wwwroot/fonts` before building. Fonts are intentionally excluded from source control. Confirm your license permits web embedding before distributing or deploying the font files. Without them, the UI uses the system sans-serif font.