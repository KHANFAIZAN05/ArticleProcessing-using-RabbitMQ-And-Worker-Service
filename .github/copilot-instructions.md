# Copilot Instructions

## Project Guidelines
- For ArticleProcessing, keep article submissions in an in-memory queue and have a background worker consume that queue to save articles to the database; do not use SQL Server as the queue.
- For ArticleProcessing, do not introduce named pipes. The standalone Worker should read articles directly from a shared queue.
- Keep deployment and operational settings in configuration or typed options rather than hardcoding them in ArticleProcessing code.
- For ArticleProcessing, keep EF Core migration tooling (Microsoft.EntityFrameworkCore.Design) in ArticleProcessing.Persistence alongside the migrations; do not add the design-time package to ArticleProcessing.API just to use it as the EF startup project.
- For ArticleDb migration requests, apply pending migrations directly without a separate preflight check.
- In the Article Studio Blazor UI, show submission messages as toast notifications rather than inline banners.
- Article Studio's Blazor UI must access persistence through the Web API, not by referencing the persistence project or connecting to the database directly.
- Improve padding and arrangement of elements on Article Studio's listing, details, and add pages, beyond merely tightening shared spacing.
- Article Studio’s bell should list only unread notifications.
- Article history belongs in a separate UserAudit table, and article access must be scoped to the authenticated owner.
- In Article Studio, sign-in and registration should use a standalone layout without the workspace sidebar or header. Signed-out visitors should land on sign-in by default.
- Articles and My Activity should keep the original white panels in light mode and the shared blue buttons, while retaining the responsive filter alignment fixes.
- For Article Studio themes, prefer genuinely dark charcoal/slate surfaces without a green tint. The Shreyu admin-dashboard screenshot is visual inspiration for the palette.
- In Article Studio, interactive controls such as buttons and dropdowns should use a subtle purple hover tint matching the sidebar menu.