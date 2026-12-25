# Conventions

- Every business table has `org_id`: implement `IOrgScoped`, which adds the query filter and write guard. `Organisation` is filtered on its id.
- `IgnoreQueryFilters()` only where there is no signed-in user (login, public pages, worker), and then filter by organisation explicitly.
- `ExecuteUpdate`, `ExecuteDelete` and raw SQL bypass the write guard. Keep the query filter on, or filter by `org_id` yourself.
- Unsafe `/api` requests need the `X-TTR-Request` header; `web/src/api.ts` sends it.
- Colours live in `web/src/theme.css` only. Gradient buttons use dark text.
- Ask before adding a new tool, service or major dependency.
- Public pages resolve their organisation, call `ITenantContext.Use`, then query normally.
- Anything that changes who holds a place goes through `Registrations.LockedAsync`.
- Email is queued as an `EmailSend` row in the same save as the change; only the worker sends.
- Follow `CODING_STANDARDS.md` when changing code. Where it differs from this file or the existing code, this file and the existing patterns win.
