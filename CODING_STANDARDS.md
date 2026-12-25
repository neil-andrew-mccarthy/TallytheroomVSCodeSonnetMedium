# Project Coding Standards

**Status:** Proposed project-wide standard\
**Applies to:** React, TypeScript, C#, ASP.NET Core, Entity Framework
Core, PostgreSQL, SQL, Docker, YAML, JSON, shell scripts and
documentation.

This document defines the conventions that developers and AI coding
agents must follow when changing this repository. It is deliberately
technology-specific: use the rules for the language or technology being
edited.

## 1. General engineering rules

1.  Follow the existing architecture and established patterns in the
    repository unless a change is explicitly approved.
2.  Prefer clear, maintainable, readable code over clever or
    unnecessarily abstract code.
3.  Make the smallest coherent change that solves the requirement. Do
    not perform unrelated refactoring.
4.  Do not duplicate business rules across the frontend, API and
    database. The backend is authoritative for business rules and data
    integrity.
5.  Keep responsibilities separated: UI components render and handle
    interaction; API controllers handle HTTP concerns; application
    services implement use cases; data access is handled through the
    existing EF Core/data-access pattern.
6.  Do not introduce a new framework, library, architectural pattern or
    project structure without explaining why it is needed.
7.  Reuse existing dependencies and utilities where appropriate. Avoid
    adding packages for functionality already available in the platform.
8.  Use meaningful names. Avoid unexplained abbreviations, magic numbers
    and deeply nested conditional logic.
9.  Keep functions and methods focused. Extract a helper when it
    improves clarity or reuse, not merely to reduce line count.
10. Do not leave dead code, commented-out code, debug output, temporary
    files or unused imports.
11. Add or update tests for changed behaviour. Do not change tests
    merely to make an incorrect implementation pass.
12. Never claim a build, test, migration or deployment succeeded unless
    it was actually run and verified.

## 2. TypeScript and TSX (React)

### Formatting and naming

-   Use the repository's configured formatter and linter. Do not
    introduce competing formatting rules.
-   Use 2 spaces for indentation unless the existing formatter specifies
    otherwise.
-   Use `PascalCase` for React component names and component files where
    the repository's convention supports it.
-   Use `camelCase` for variables, functions, hooks and object
    properties.
-   Prefix custom React hooks with `use`.
-   Use `UPPER_SNAKE_CASE` for genuine module-level constants, not every
    `const`.
-   Prefer descriptive names such as `eventRegistration` over vague
    names such as `data` or `item`.

### Type safety

-   Prefer `type` or `interface` definitions that clearly describe data
    contracts.
-   Avoid `any`. Use `unknown` when a value is genuinely unknown, then
    narrow or validate it.
-   Do not silence TypeScript errors with `@ts-ignore` or broad type
    assertions. If unavoidable, use the narrowest suppression and
    explain it.
-   Avoid non-null assertions (`!`) unless the invariant is clear and
    documented.
-   Use explicit return types for exported functions and complex
    functions where they improve readability.
-   Represent optional values accurately. Handle `null` and `undefined`
    deliberately.
-   Keep API request and response types aligned with the backend
    contract. Do not invent frontend-only assumptions about server data.

### React practices

-   Use function components and hooks; follow the project's existing
    state-management approach.
-   Keep components focused. Extract reusable UI or logic when there is
    a genuine reuse or readability benefit.
-   Do not mutate React state, props or arrays/objects held in state.
    Create updated copies.
-   Use stable, meaningful keys when rendering lists; do not use array
    indexes as keys when items can be reordered, inserted or deleted.
-   Keep side effects in the appropriate hooks or event handlers. Do not
    perform side effects during render.
-   Include correct dependencies in `useEffect`, `useMemo` and
    `useCallback`. Do not suppress hook dependency warnings without a
    clear reason.
-   Do not use `useEffect` to calculate values that can be derived
    during render.
-   Ensure loading, empty, success and error states are handled for
    asynchronous UI.
-   Make forms accessible: labels, validation messages, keyboard
    operation and sensible focus behaviour.
-   Avoid placing business rules or database assumptions inside
    presentation components.

### API calls and errors

-   Use the existing API client/service layer rather than scattering raw
    `fetch` or HTTP calls throughout components.
-   Centralise base URLs and environment-specific configuration; never
    hard-code production endpoints or secrets.
-   Handle non-success HTTP responses and network failures explicitly.
-   Prevent duplicate submissions where relevant and show useful user
    feedback.
-   Treat all client-side validation as a usability aid; the API must
    validate independently.

## 3. C# and ASP.NET Core

### C# conventions

-   Follow Microsoft's C# conventions and the repository's
    `.editorconfig`.
-   Use 4 spaces for indentation and Allman braces (opening brace on a
    new line).
-   Use `PascalCase` for namespaces, types, methods and public
    properties.
-   Use `camelCase` for parameters and local variables.
-   Use `_camelCase` for private instance fields.
-   Use `var` when the type is obvious from the expression; otherwise
    use an explicit type.
-   Prefer `string`, `int`, `bool` and other C# language keywords.
-   Use nullable reference types consistently with the project
    configuration.
-   Prefer immutable data and `readonly` fields where practical.
-   Use dependency injection; do not instantiate infrastructure
    dependencies directly inside controllers or business services.
-   Avoid static mutable state.

### ASP.NET Core API

-   Keep controllers thin. Controllers should handle HTTP concerns,
    model binding, authorization and response mapping; business
    workflows belong in application/service classes.
-   Use `ControllerBase` and `[ApiController]` for API controllers
    unless the existing project deliberately uses another established
    pattern.
-   Use appropriate HTTP methods and status codes (`GET`, `POST`, `PUT`,
    `PATCH`, `DELETE`; `200`, `201`, `204`, `400`, `401`, `403`, `404`,
    `409`, `500` as appropriate).
-   Use DTOs/request models for API contracts. Do not expose EF Core
    entities directly as API responses.
-   Validate incoming data on the server. Use the existing validation
    approach and return consistent, actionable validation errors.
-   Apply authentication and authorization policies to protected
    endpoints. Never rely on frontend route protection alone.
-   Do not expose stack traces, internal exception details, secrets or
    database information to clients.
-   Use the application's established error-handling middleware and
    consistent error response format.
-   Use cancellation tokens for request-bound asynchronous I/O where
    practical.
-   Use `async`/`await` for I/O-bound operations. Do not use `.Result`,
    `.Wait()` or `async void` in normal application code.
-   Do not return `IQueryable` from API boundaries or allow database
    queries to execute after the request scope.
-   Use pagination for potentially large collections. Apply filtering
    and sorting on the server where appropriate.
-   Do not log passwords, tokens, personal data or other sensitive
    information.

### Services and dependency injection

-   Register services with the appropriate lifetime: singleton only for
    stateless/thread-safe shared services; scoped for
    request/business-operation services; transient for lightweight
    services where appropriate.
-   Avoid injecting a scoped dependency into a singleton.
-   Keep interfaces where they provide a useful boundary, test seam or
    abstraction; do not create an interface for every class
    automatically.
-   Keep business rules out of controllers and infrastructure-specific
    code.
-   Make transaction boundaries explicit for operations that must
    succeed or fail together.

### Configuration and security

-   Use strongly typed options for related configuration where
    appropriate.
-   Keep secrets out of source control, logs, Docker images and
    client-side code. Use environment variables or the hosting
    platform's secret store.
-   Validate required configuration at startup.
-   Use HTTPS outside local development.
-   Apply least-privilege access to endpoints, services and database
    accounts.
-   Validate and constrain file uploads, external URLs and user-supplied
    input.
-   Use parameterised queries; never concatenate untrusted input into
    SQL.

## 4. Entity Framework Core

-   Use the repository's existing `DbContext`, entity configuration and
    migration conventions.
-   Keep entity models focused on persistence/domain concerns; use DTOs
    for API input and output.
-   Configure relationships, indexes, constraints, lengths and delete
    behaviour explicitly where they matter.
-   Avoid loading more columns or rows than required.
-   Use projections (`Select`) for read-only API results rather than
    loading full entity graphs unnecessarily.
-   Use `AsNoTracking()` for read-only queries where tracking is not
    required.
-   Avoid N+1 query patterns. Use deliberate projections or includes; do
    not add broad `Include` chains without checking the resulting query.
-   Do not call `ToList()` or otherwise materialise a query before
    filters, sorting and paging have been applied.
-   Use asynchronous EF Core methods for I/O (`ToListAsync`,
    `SingleOrDefaultAsync`, `SaveChangesAsync`, etc.).
-   Do not run concurrent operations on the same `DbContext` instance.
-   Use transactions when multiple database operations must be atomic;
    understand EF Core's default `SaveChanges` transaction behaviour.
-   Create migrations for schema changes. Review generated migration and
    model snapshot before committing.
-   Never edit an already-applied production migration to change
    history. Add a new migration to correct or extend the schema.
-   Do not run destructive migrations or change production data without
    explicit approval, a backup/rollback plan and a reviewed deployment
    procedure.
-   Do not use `EnsureCreated()` as a substitute for migrations in a
    production relational application.

## 5. PostgreSQL and SQL

### SQL style

-   Use uppercase SQL keywords and `snake_case` for table, column, index
    and constraint names.
-   Use explicit column lists in `INSERT` statements; never depend on
    physical column order.
-   Qualify columns with table aliases in multi-table queries.
-   Prefer explicit `JOIN` syntax over implicit joins.
-   Use parameterised SQL. Never build SQL by concatenating user input.
-   Use constraints to protect data integrity: `NOT NULL`, `UNIQUE`,
    `CHECK`, foreign keys and appropriate primary keys.
-   Use transactions for related multi-statement changes.
-   Add indexes based on query patterns and measured performance; avoid
    adding indexes speculatively.
-   Review query plans for expensive queries using `EXPLAIN` and, where
    appropriate, `EXPLAIN ANALYZE`.
-   Avoid `SELECT *` in application queries where a defined projection
    is more appropriate.
-   Store timestamps consistently. Prefer `timestamp with time zone`
    (`timestamptz`) for instants in time; define the application's UTC
    handling policy explicitly.
-   Use appropriate numeric types for money and precise quantities; do
    not use floating-point types for exact monetary values.
-   Define deletion behaviour deliberately. Do not cascade-delete
    business records without understanding the consequences.
-   Treat migrations and data backfills as production changes: make them
    repeatable where possible, safe for existing records and reviewed
    before execution.

### PostgreSQL-specific considerations

-   Use PostgreSQL-supported syntax and data types; do not assume SQL
    Server-specific behaviour.
-   Use `uuid` for identifiers only where it fits the existing schema
    and application conventions.
-   Use `jsonb` only for genuinely flexible/semi-structured data, not as
    a substitute for relational modelling.
-   Be deliberate about case sensitivity, collation and text search.
-   Avoid long-running locks during deployments. For large tables,
    consider staged or concurrent schema changes where supported.

## 6. JavaScript, HTML and CSS

-   Prefer TypeScript for application logic. Use plain JavaScript only
    where required by tooling or existing code.
-   Use semantic HTML elements and accessible labels.
-   Keep styling in the project's established CSS approach (CSS modules,
    plain CSS, Tailwind, etc.); do not introduce another styling system
    without approval.
-   Use class names that describe purpose rather than appearance where
    practical.
-   Avoid inline styles for substantial or reusable styling.
-   Do not manipulate the DOM directly when React state and rendering
    should be used.
-   Ensure layouts work at supported screen sizes and do not rely on
    colour alone to communicate meaning.
-   Avoid unsafe HTML injection. Do not use `dangerouslySetInnerHTML`
    with untrusted content.

## 7. JSON, environment files and configuration

-   Use valid JSON: double-quoted property names and strings, no
    comments or trailing commas.
-   Keep configuration environment-specific and avoid committing
    credentials.
-   Keep `.env.example` populated with variable names and safe
    placeholder values only; never copy real secrets into it.
-   Do not commit local `.env` files, credentials, connection strings
    containing passwords, certificates or private keys.
-   Validate configuration at application startup where practical.
-   Avoid duplicating the same setting in multiple configuration sources
    without a clear precedence rule.

## 8. Docker and Docker Compose

-   Use explicit, supported base image tags; avoid `latest` for
    reproducible builds.
-   Use multi-stage builds where appropriate so runtime images do not
    contain build tooling unnecessarily.
-   Run containers as a non-root user where practical.
-   Do not bake secrets into Dockerfiles, image layers or build
    arguments.
-   Use `.dockerignore` to exclude build output, `.git`, local secrets
    and unnecessary files.
-   Use named volumes for persistent local development data where
    appropriate.
-   Define service health checks and readiness dependencies where
    useful; do not assume a started container means its service is
    ready.
-   Keep development and production container configuration separate
    where their needs differ.
-   Pin and review dependency/base-image updates. Rebuild images when
    security updates are required.
-   Do not expose database ports publicly unless there is a specific,
    secured operational need.

## 9. YAML and GitHub Actions

-   Use consistent indentation (2 spaces) and valid YAML.
-   Quote values when YAML type coercion could change their meaning.
-   Give workflow and job names clear, descriptive names.
-   Pin third-party actions to a full commit SHA where practical; review
    updates before changing pins.
-   Grant the minimum required `permissions` to each workflow.
-   Do not print secrets or pass them in command-line arguments where
    they may be exposed.
-   Separate build, test and deployment steps. Production deployment
    must use protected environments/approval controls where available.
-   Ensure CI fails when build, lint, type-check or test steps fail.
-   Do not deploy automatically from untrusted pull requests.

## 10. Shell scripts and command-line operations

-   Prefer scripts that are repeatable and safe to run more than once.
-   Quote variables and handle paths containing spaces.
-   Fail clearly on errors; use strict error handling appropriate to the
    shell.
-   Validate required inputs before making changes.
-   Avoid destructive commands and broad wildcards. Explain the impact
    before running them.
-   Never place credentials in scripts or command history.
-   Do not run production database, migration or deployment commands
    without explicit authorisation.

## 11. Testing standards

-   Add unit tests for business logic and edge cases.
-   Add API/integration tests for important endpoint behaviour,
    validation, authorization and persistence.
-   Add frontend tests for important user interactions, validation and
    error states using the test framework already in the repository.
-   Test success, invalid input, unauthorised access, not-found cases
    and relevant failure paths.
-   Keep tests deterministic. Do not depend on real production services
    or production data.
-   Use isolated test databases or disposable test infrastructure for
    integration tests.
-   Do not weaken assertions or remove tests simply to obtain a passing
    build.
-   Run the relevant formatter, linter, type-check, build and tests
    before reporting completion. State clearly what was and was not run.

## 12. API and data-contract consistency

-   Treat API routes, request DTOs, response DTOs and validation rules
    as explicit contracts.
-   Use consistent naming and response/error shapes across endpoints.
-   Keep frontend types aligned with API contracts. If the project has
    OpenAPI/Swagger generation or generated client types, use the
    established mechanism.
-   When changing a contract, update all affected frontend calls,
    backend handlers, tests and documentation.
-   Avoid breaking existing clients unless the change is explicitly
    approved and versioning/migration is considered.

## 13. Documentation and comments

-   Write comments to explain why a non-obvious decision exists, not to
    narrate straightforward code.
-   Update README and relevant technical documentation when setup,
    configuration, architecture or operational behaviour changes.
-   Document environment variables without recording their secret
    values.
-   Keep Markdown headings hierarchical and code examples executable
    where possible.

## 14. Rules for AI coding agents

Before making a change:

1.  Inspect the repository structure, project files, existing
    conventions and relevant implementation.
2.  Identify the languages and frameworks actually used. Do not assume a
    technology is present just because it appears in this document.
3.  Explain the proposed approach and identify affected frontend, API,
    database, tests and configuration.
4.  Preserve the existing architecture, stack, naming and folder
    structure unless a change is requested.
5.  Ask before introducing a new dependency, changing architecture,
    altering authentication/authorisation, or making a breaking
    API/database change.

While making a change:

1.  Work on the requested feature only; do not rewrite unrelated files.
2.  Do not replace React, TypeScript, ASP.NET Core, EF Core or
    PostgreSQL with alternative technologies.
3.  Do not create a second database schema or duplicate entities to work
    around understanding the existing schema.
4.  Do not change production data, production configuration, secrets or
    deployment settings.
5.  Use EF Core migrations for schema changes and explain their impact.
6.  Keep changes compatible with the existing Docker and CI/CD workflow.

Before finishing:

1.  Run relevant formatting, linting, type checks, builds and tests.
2.  Review the diff for unrelated changes, secrets, generated files and
    accidental data/configuration changes.
3.  Summarise files changed, behaviour added, migrations required and
    any risks.
4.  Report exact commands run and their results. Clearly identify
    anything not tested.
5.  Do not merge, deploy or apply production migrations unless
    explicitly authorised.

## 15. Recommended enforcement

A standards document guides behaviour, but automated tools make it
consistent. Configure and use the tools already present in the
repository before adding new ones.

  -----------------------------------------------------------------------
  Area                                Recommended enforcement
  ----------------------------------- -----------------------------------
  C# formatting and conventions       `.editorconfig`, `dotnet format`,
                                      .NET analyzers

  TypeScript/TSX linting              ESLint with typescript-eslint and
                                      React rules

  TypeScript/TSX formatting           Prettier

  Type checking                       `tsc --noEmit` or the existing
                                      project type-check script

  PostgreSQL migrations               EF Core migration review and
                                      automated integration tests

  Docker                              Docker build in CI; image and
                                      configuration review

  YAML                                YAML-aware editor/CI validation

  All changes                         GitHub Actions build, lint,
                                      type-check and test gates
  -----------------------------------------------------------------------

Do not blindly add or reconfigure tooling in an established repository.
First inspect `package.json`, lockfiles, `.editorconfig`, `.csproj`,
solution files and GitHub workflows. Then propose the smallest set of
changes needed to enforce these standards.

## 16. Reference standards

These references inform this document; the project-specific rules above
take precedence where they deliberately establish a convention.

-   [Microsoft C# coding
    conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions)
-   [ASP.NET Core best
    practices](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/best-practices)
-   [Microsoft TypeScript/JavaScript code review
    guidance](https://microsoft.github.io/code-with-engineering-playbook/code-reviews/recipes/javascript-and-typescript/)
-   [TypeScript ESLint documentation](https://typescript-eslint.io/)
-   [Prettier documentation](https://prettier.io/docs/)
-   [PostgreSQL documentation](https://www.postgresql.org/docs/)
-   [Docker build best
    practices](https://docs.docker.com/build/building/best-practices/)
-   [GitHub Actions security
    hardening](https://docs.github.com/en/actions/security-for-github-actions/security-guides/security-hardening-for-github-actions)
