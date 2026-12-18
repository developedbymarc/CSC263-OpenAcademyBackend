# OpenAcademy

OpenAcademy is the ASP.NET Core backend for an online learning platform. It provides course authoring and enrollment, lesson and quiz delivery, learner progress and certificates, and moderation and administration APIs. The frontend is maintained separately; see the [frontend integration guide](docs/frontend-integration.md) for API usage, permissions, and learner/instructor flows.

## Features

- Cookie-based authentication with CSRF protection, role-based authorization, and account lifecycle management.
- Course catalog, instructor course authoring, modules, lessons, course thumbnails, and private lesson assets.
- Module-scoped quizzes with configurable pass thresholds, automatically scored attempts, and saved results.
- Lesson completion and course/module progress tracking. Certificate HTML is available after all published lessons are completed and every published quiz has a passing attempt.
- User-submitted and automatic moderation reports, moderator/admin workflows, and a database-managed banned-word list.
- Admin dashboards, platform reports, and account/course/content status management.
- S3-compatible media storage, image processing, video transcoding, and email templates.

## Technology

- .NET 10 / ASP.NET Core Web API
- PostgreSQL with Entity Framework Core and Npgsql
- S3-compatible object storage
- ImageMagick for image processing; `ffmpeg` and `ffprobe` for video processing
- Scalar and OpenAPI for development-time API exploration

## Requirements

- .NET 10 SDK
- PostgreSQL
- An S3-compatible service and the configured private and public buckets
- SMTP service for email flows (Mailpit is suitable for local development)
- `ffmpeg` and `ffprobe` available on `PATH` when running outside the provided container image

## Local setup

1. Copy `.env.example` to `.env` and replace the example values as needed. The checked-in values are for local testing only; do not use them in production. Keep `.env`, private keys, and real credentials out of version control.
2. Provision PostgreSQL and S3-compatible storage, create the two distinct buckets named in the environment, and configure the storage credentials and access policies. Configure SMTP if testing email delivery.
3. Configure `KeyProtection__CertificatePath` and `KeyProtection__PrivateKeyPath` to point to a matching certificate/private-key pair. Supply these files locally; they are not included in the repository.
4. Restore dependencies, apply migrations, and start the API:

   ```sh
   dotnet restore
   dotnet run -- migrate
   dotnet run
   ```

`dotnet run -- migrate` applies the checked-in EF Core migrations and exits. If `Database__MigratorConnectionString` is configured, migrations use that connection; normal application requests use `Database__ConnectionString`.

The API seeds its application roles at startup, but it does **not** create a Root account automatically. On first setup, you must create the bootstrap Root account from an interactive terminal:

```sh
dotnet run -- bootstrap-root
```

Follow the prompts to set the account email, username, and password. Root is a bootstrap identity and is distinct from the Admin role used by admin endpoints.

In Development, OpenAPI JSON is available at `/openapi/v1.json` and the Scalar UI at `/scalar/v1`. These docs are not mapped by the application outside the Development environment.

## Configuration

Configuration can be supplied through standard ASP.NET Core configuration providers. Environment variables use double underscores in place of `:` (for example, `Database__ConnectionString`). The app loads a local `.env` file when present.

| Area | Important settings |
|---|---|
| Authentication | `Jwt__*`, `RefreshToken__*` |
| Frontend and CSRF | `Frontend__Origin`, `Csrf__*` |
| Database | `Database__ConnectionString`, optional `Database__MigratorConnectionString` |
| Media storage | `S3__Endpoint`, `S3__BucketName`, `S3__PublicBucketName`, credentials, and optional `S3__PublicEndpoint` |
| Key protection | `KeyProtection__CertificatePath`, `KeyProtection__PrivateKeyPath` |
| Email | `SmtpEmail__*` |
| Media processing | `Media__*`, including `FfmpegPath` and `FfprobePath` |

Use separate private and public buckets. The private bucket stores lesson assets, which are delivered through expiring signed URLs. The public bucket stores public images such as avatars and course thumbnails. Grant the API identity only the storage actions it needs, and configure public reads at the bucket/policy layer rather than relying on object ACLs.

## Running with the container image

The repository's `Containerfile` builds a Linux x64 image with the .NET 10 runtime and bundled `ffmpeg`/`ffprobe`. It exposes port `8080`. Build it from the repository root:

```sh
podman build -t openacademy-api -f Containerfile .
```

Provide production configuration and persistent storage outside the image. Do not bake credentials, certificates, or database files into the container. The API does not include PostgreSQL or an S3-compatible storage server; provision and configure those separately. Production deployment notes and orchestration are environment-specific.

## Tests and checks

Run the available project checks with:

```sh
dotnet build
dotnet test
```

## API integration

The API uses cookie authentication for browser clients. Cross-origin browser requests must include credentials, and every `POST`, `PUT`, `PATCH`, and `DELETE` request must include the CSRF request token obtained from `GET /Auth/csrf`. The server remains the source of truth for permissions and content visibility.

See [`docs/frontend-integration.md`](docs/frontend-integration.md) for endpoint contracts, authorization expectations, SDK generation, Svelte guidance, and end-to-end flows.
