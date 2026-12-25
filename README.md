# TallyTheRoom

Registration and lead management for small UK training companies.

## Run it locally

Needs the .NET 10 SDK, Node 22.12+ and Docker.

```sh
docker compose up -d                                              # PostgreSQL :5440, test mailbox :8035
dotnet run --project src/TallyTheRoom.Api --launch-profile http   # API :5280, applies migrations
cd web && npm install && npm run dev                              # app :5273
dotnet run --project src/TallyTheRoom.Worker                      # sends email and runs scheduled jobs
```

Open http://localhost:5273. To run the API and worker in containers instead:
`docker compose --profile app up --build`, then open http://localhost:8290.

## Test

```sh
dotnet test                    # API and data isolation, against a throwaway PostgreSQL container
cd web && npm run e2e          # sign-up journey; needs `docker compose up -d`

# The full journey (import, publish, register, waitlist, check-in, close, ROI), against containers:
docker compose --profile app up -d --build
cd web && E2E_BASE_URL=http://localhost:8290 npm run e2e
```

## Layout

| Path | Contents |
|---|---|
| `src/TallyTheRoom.Data` | Entities, `AppDbContext`, migrations |
| `src/TallyTheRoom.Core` | Registration, waitlist, scoring, email, import and export rules |
| `src/TallyTheRoom.Api` | ASP.NET Core API; serves the built web app in production |
| `src/TallyTheRoom.Worker` | Scheduled jobs, deployed as its own service |
| `web` | React, TypeScript, Vite, Tailwind |
| `tests` | xUnit |

## Database changes

```sh
dotnet ef migrations add <Name> -p src/TallyTheRoom.Data -s src/TallyTheRoom.Api -o Migrations
```

## Hosting

Build `Dockerfile.api` and `Dockerfile.worker` as two services. Settings are environment variables:

| Variable | Service | Notes |
|---|---|---|
| `ConnectionStrings__Default` | both | Npgsql form: `Host=…;Port=…;Database=…;Username=…;Password=…`, not a `postgres://` URL |
| `Database__MigrateOnStartup` | API | `true` while there is a single API instance |
| `TrustProxyHeaders` | API | `true` only behind a proxy you trust, as on Railway |
| `PORT` | API | Optional; the container listens on 8080 otherwise |
| `App__PublicUrl` | both | Public address of the app, used in every emailed link |
| `Email__ResendApiKey` | worker | Without it, email goes to SMTP (`Email__Smtp__Host`, `Email__Smtp__Port`) |
| `Email__From` | worker | An address on your verified sending domain |
| `Email__ResendWebhookSecret` | API | Signing secret for the webhook at `/api/webhooks/resend` (`email.opened`, `email.clicked`) |
| `Storage__S3__Bucket`, `__ServiceUrl`, `__AccessKey`, `__SecretKey`, `__Region` | API | Any S3-compatible storage. **Without it, images are lost on redeploy.** |

The API requires HTTPS for its session cookie outside Development.

## Behaviour worth knowing

- Net profit is ticket revenue plus won deals minus costs. ROI is net profit divided by costs.
- Ticket revenue counts every booking marked Paid. Untick Paid when you refund.
- Imports fill blank fields and add tags; they never overwrite what is already held.
- Unsubscribing stops invitations and no-show follow-ups, not emails about a booking.
- A lapsed waitlist offer cancels that waitlist place and offers it to the next person.
- No-show recovery offers the next published event from the same template, or with the same title.
- Email opens and clicks, and so smart send times, need Resend. They are not tracked in local testing.
