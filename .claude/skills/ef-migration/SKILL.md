---
name: ef-migration
description: Use when a MiniBank change adds, renames or removes an entity, column, index or constraint. Creates and checks an EF Core migration safely.
---

# EF Core migration

1. Change the entity and its configuration in `backend/src/MiniBank.Api/Data/`.
   Configure columns explicitly (snake_case names, `HasMaxLength`, required, indexes).
2. Create the migration from the repository root:

   ```bash
   dotnet tool restore
   dotnet ef migrations add <PascalCaseName> \
     --project backend/src/MiniBank.Api --output-dir Data/Migrations
   ```

3. Read the generated `Up` and `Down`. Reject and redo it if it:
   - drops and recreates a column that should be renamed (use `RenameColumn`);
   - adds a non-nullable column to a table with data without a default;
   - touches tables unrelated to the change.
4. Check the model is in sync: `dotnet ef migrations has-pending-model-changes --project backend/src/MiniBank.Api`
   must report no changes.
5. Run the integration tests: they apply all migrations to a fresh PostgreSQL container, so a
   broken migration fails there.
6. Never edit a migration that is already on `main`; add a new one.
