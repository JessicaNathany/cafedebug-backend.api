# Contributing to Café Debug API ☕🚀

## About the project 📑
This project is the backend API for the Café Debug website. It’s currently running in production on ASP.NET Core MVC. The goal is to separate the frontend (FE) from the backend (BE) to better scale the site, build new pages and allow open‑source contributions.

The site includes an Admin module for managing episodes, banners, jobs and ads. New features will be described in issues or future documentation. The main screens are:

### Admin
- Episodes (CRUD)
- Banner (CRUD)
- Jobs (CRUD to manage positions, admin only)
- Team (CRUD for podcast members)
- Debuggers (CRUD for open‑source contributors)

### FE
**Current features:**
- Home (banner and latest 3 episodes)
- List episodes
- List Team members

**Upcoming features:**
- List books
- List debuggers
- List contributors (directly from GitHub)
- List job openings
- Translations (PT‑BR and ENG‑US)
- Search

---

## How to contribute 🤝

Pick up an issue on GitHub to develop a feature or fix a bug. Use the branch naming convention below:
- **feature:** `feature/feature-name`
- **bug:** `fix/bug-name`

Your PR will be reviewed to ensure standards and business requirements are met.

---

## Development guidelines 📝
- Do **not** use minimal APIs – follow the controller model.
- Use English throughout.
- Choose clear, verbose names.
- Avoid unnecessary comments (except for business rules).
- Prefer simple solutions; avoid unnecessary complexity.
- Add unit tests for new features/changes.
- Don’t install redundant libraries (e.g. if you use xUnit, don’t add NSubstitute without justification).
- Notify before modifying the `debug-automation` project.
- Suggestions for features/libraries should be opened as issues.
- Use **records** for DTO classes such as Requests and Responses.
- Employ rich domain models for entities; encapsulate business logic when needed.
- Never expose sensitive data in code or logs.
- Keep dependencies up‑to‑date and remove unused ones.
- Follow semantic versioning for releases.
- Be respectful and open to everyone’s suggestions.
- Handle errors consistently and securely.
- Test locally before submitting a PR.

## Running the tests

Run from the repository root with the SDK declared in `global.json`.

```sh
dotnet test tests/cafedebug.backend.api.test/cafedebug.backend.api.test.csproj -c Release
dotnet test tests/cafedebug.backend.api.integration.test/cafedebug.backend.api.integration.test.csproj -c Release
dotnet test cafedebug-backend.api.sln -c Release
```

The first command runs the Docker-free suite. Put direct action tests in `Api/Controllers` and HTTP routing, binding, serialization, and authorization contract tests in `Api/Http`. Keep scenario inputs and assertions visible. Use Arrange, Act, Assert and share repeated setup through focused fixtures or builders. A theory works well for input variations with the same expected behavior.

The second command runs MySQL persistence tests and HTTP end-to-end tests. The last command runs both projects. Start Docker for either command that includes integration tests. Testcontainers opens a disposable MySQL container and each test creates its own temporary database. The repository ships its schema fixture and the tests insert synthetic rows locally. The legacy `scripts/test-episode-guests-mysql.sh` command uses the same Docker setup and checked-in fixture. The `CAFEDEBUG_SCHEMA` override has been retired.

Use `Persistence` for behavior that depends on the MySQL provider and `EndToEnd` for requests through the API entry point. For a schema change, follow the [schema fixture refresh procedure](../tests/cafedebug.backend.api.integration.test/Fixtures/Schema/README.md) and run the integration suite including the schema variants.

Find test counts, coverage, and static analysis in the [GitHub Actions run summary and artifacts](../DEPLOYMENT.md#ci-and-pull-requests).

---

## Submitting your PR 📬

When opening a PR, include in the description:
- **Feature/Bug:** A description of the feature or bug
- **Description:** Details of the changes made

---

## Running the project locally 🖥️

1. Clone the [debug-automation](https://github.com/JessicaNathany/debug-automation) project to spin up the local database and test environments. Use the user `debugcafe@local.com`. Configure Postman with the `cafe-collection.json` file at the repo root.

2. Make the script executable:
   ```bash
   chmod +x cafedebug-setup.sh
   ```

3. Run the database script:
   ```bash
   ./cafedebug-setup.sh
   ```

   ![screenshot](https://github.com/user-attachments/assets/5b8949f0-ad8c-49f3-b2a4-f389950c3b5a)

   ![screenshot](https://github.com/user-attachments/assets/defd3d75-288b-400a-aa92-1d7ca7a9a5b4)

4. The project targets .NET 10.
   **Windows (Visual Studio):** just run it normally.
   **Linux/Mac:**
   1. Install .NET SDK 10
   2. Clone the backend API:
      ```bash
      git clone https://github.com/JessicaNathany/cafedebug-backend.api.git
      ```
   3. Restore packages:
      ```bash
      dotnet restore
      ```
   4. Run the application:
      ```bash
      dotnet run --project src/cafedebug-backend.api/cafedebug-backend.api.csproj
      ```

---
## Example environment variable configuration

### For Visual Studio (Windows)
Add to your `Properties/launchSettings.json`:

```json
{
  "profiles": {
    "cafedebug-backend.api": {
      "commandName": "IISExpress",
      "launchBrowser": true,
      "launchUrl": "swagger",
      "environmentVariables": {
        "ASPNETCORE_ENVIRONMENT": "Development",
        "ConnectionStrings__CafedebugConnectionStringMySQL": "server=localhost;port=3307;database=cafedebug-mysql-local;user=root;password=root; sslmode=none",
        "SMTP_SERVER": "smtp.gmail.com",
        "SMTP_NAME": "Café Debug - Fale conosco",
        "SMTP_PORT": "587",
        "SMTP_PASSWORD": "123465",
        "SMTP_FROM": "faleconosco.cafedebug@gmail.com",
        "Storage__AWS__S3__Bucket": "cafedebug-images",
        "Storage__AWS__S3__ServiceUrl": "http://localhost:9000",
        "Storage__AWS__S3__BaseUrl": "http://localhost:9000/cafedebug-images",
        "Storage__AWS__S3__ForcePathStyle": "true",
        "Storage__AWS__S3__UseHttp": "true",
        "AWS_ACCESS_KEY_ID": "your-local-s3-access-key",
        "AWS_SECRET_ACCESS_KEY": "your-local-s3-secret-key",
        "FORGOT_PASSWORD_URL": "http://www.cafedebug.com.br/forgot-password"
      },
      "applicationUrl": "http://localhost:46370"
    }
  }
}
```

### For Mac/Linux
Export before running the project:

```bash
export ASPNETCORE_ENVIRONMENT=Development
export ConnectionStrings__CafedebugConnectionStringMySQL="server=localhost;port=3307;database=cafedebug-mysql-local;user=root;password=root; sslmode=none"
export SMTP_SERVER="smtp.gmail.com"
export SMTP_NAME="Café Debug - Fale conosco"
export SMTP_PORT="587"
export SMTP_PASSWORD="123465"
export SMTP_FROM="faleconosco.cafedebug@gmail.com"
export Storage__AWS__S3__Bucket="cafedebug-images"
export Storage__AWS__S3__ServiceUrl="http://localhost:9000"
export Storage__AWS__S3__BaseUrl="http://localhost:9000/cafedebug-images"
export Storage__AWS__S3__ForcePathStyle="true"
export Storage__AWS__S3__UseHttp="true"
export AWS_ACCESS_KEY_ID="your-local-s3-access-key"
export AWS_SECRET_ACCESS_KEY="your-local-s3-secret-key"
export FORGOT_PASSWORD_URL="http://www.cafedebug.com.br/forgot-password"
```

> Adjust values according to your environment.

If you have questions, open an issue! Happy contributing! 🚀
