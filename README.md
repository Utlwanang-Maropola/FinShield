# FinShield – Financial Fraud Detection & Spending Insights

FinShield is a full-stack financial analytics application for managing transactions, exploring spending patterns, and identifying potentially suspicious activity.

Built with **Angular 19**, **TypeScript**, **ASP.NET Core 10**, **C#**, and **SQL Server**.

> **Project scope:** FinShield is a portfolio and learning project. Its fraud detection uses configurable rules and statistical outlier detection; it is not a machine-learning model, a banking product, or a substitute for a bank's fraud monitoring systems.

---

## Overview

FinShield provides a simulated banking analytics experience. Users can record and import transactions, review spending trends, receive rule-based financial insights, and investigate suspicious activity. An administrator can monitor activity across the system and manage user accounts.

## Features

### User features

- **Authentication** – Register and sign in using JWT authentication with role-based access.
- **Transaction management** – Create, edit, and delete income and expense transactions.
- **CSV import** – Import transactions in bulk, including CSV fields containing quoted commas; uploads are limited to 5 MB.
- **Fraud and anomaly alerts** – Flag transactions that meet configured risk rules.
- **Spending dashboard** – Review monthly trends, category breakdowns, and savings rate.
- **Financial insights** – Generate rule-based observations from spending activity.
- **Alert lifecycle management** – Recalculate risk when a transaction is edited and synchronise its alert.

### Admin features

- View system-wide user, transaction, and alert statistics.
- Review and resolve fraud alerts across users.
- Suspend and reactivate user accounts.

## Fraud detection

The `FraudDetectionService` evaluates expense transactions against five detection rules:

| Rule | Trigger |
|---|---|
| Large transaction | Amount exceeds 3× the user's 30-day average. |
| Spending spike | Same-category spending is more than 200% of the previous month's spend. |
| Transaction velocity | At least 5 prior transactions occurred within 10 minutes. |
| Unusual hour | Transaction occurs between 01:00 and 04:00 local time. |
| Z-score outlier | Amount exceeds 2.5 standard deviations above the user's historical mean. |

The rules contribute to a composite risk score from 0 to 100. A score of **40 or higher** is treated as suspicious.

When a transaction is edited, FinShield reruns the analysis and updates the associated alert where necessary. An alert can be created, updated, reopened, or dismissed based on the new result.

## Technology stack

| Area | Technology |
|---|---|
| Frontend | Angular 19, TypeScript, Angular Material |
| Backend | ASP.NET Core 10 Web API, C# |
| Data access | Entity Framework Core 10 |
| Database | SQL Server |
| Authentication | JWT bearer tokens, refresh tokens, role-based authorization |
| Architecture | Layered Core, Infrastructure, and API projects |
| Fraud detection | Rule-based detection and Z-score analysis |
| Backend testing | xUnit, API integration tests |
| Frontend testing | Jasmine, Karma |
| CI | GitHub Actions |

## Architecture and project structure

The solution separates domain logic, infrastructure concerns, and HTTP API functionality.

```text
FinShield/
├── .github/
│   └── workflows/
│       └── ci.yml
├── FinShield.API/              # ASP.NET Core API and controllers
├── FinShield.Core/             # Domain entities, interfaces, and logic
├── FinShield.Infrastructure/   # EF Core, database, and repositories
├── FinShield.Tests/            # Backend unit and integration tests
├── FinShield.Client/           # Angular frontend
├── FinShield.slnx
└── README.md
```

## Security

The application includes several security controls:

- Passwords are hashed using BCrypt.
- JWT validation checks issuer, audience, lifetime, and signing key.
- Refresh tokens are stored as hashes in the database.
- Refresh cookies use HttpOnly and Secure attributes, with a restricted path.
- Authentication endpoints have rate limits.
- Refresh and logout requests validate their origin.
- Account activity is checked when authenticating requests.
- Administrative operations are protected by server-side role authorization.
- User-owned resources are scoped to the authenticated user.

These controls are part of a portfolio implementation and should not be interpreted as a completed production security assessment.

## Automated testing

The backend test project contains unit and API integration tests covering:

- Fraud detection rules and financial insights.
- Transaction workflows and fraud-alert lifecycle behaviour.
- Authentication, refresh-token handling, and account suspension.
- User data isolation and administrative authorization.
- Repository behaviour and DTO contracts.
- CSV import validation and controller behaviour.

Run the backend tests from the repository root:

```bash
dotnet test FinShield.slnx --configuration Release
```

The Angular project also contains unit tests. Run them from the client directory:

```bash
cd FinShield.Client
npm ci
npm test
```

## Continuous integration

The GitHub Actions workflow at `.github/workflows/ci.yml` runs on pushes and pull requests targeting `main`.

- **Backend job:** restores and builds the .NET solution, runs backend tests, collects Cobertura coverage, and uploads the coverage report as a workflow artifact.
- **Frontend job:** installs dependencies from the npm lockfile and builds the Angular application.

View workflow runs and their results on the [FinShield GitHub Actions page](https://github.com/Utlwanang-Maropola/FinShield/actions).

## Getting started

### Prerequisites

- .NET 10 SDK
- Node.js 20 or later
- SQL Server
- Angular CLI (optional globally; it can also be run through the project npm scripts)

### 1. Configure the backend

The API requires a database connection string and JWT configuration. Set the following environment variables before starting the API:

| Variable | Purpose |
|---|---|
| `ConnectionStrings__DefaultConnection` | SQL Server connection string |
| `Jwt__Key` | JWT signing key (at least 32 bytes) |
| `Jwt__Issuer` | Expected JWT issuer; default project value: `finshield-api` |
| `Jwt__Audience` | Expected JWT audience; default project value: `finshield-client` |

For local development, use .NET User Secrets or environment variables. Do not commit secrets or production connection strings to source control.

### 2. Restore, build, and run the API

From the repository root:

```bash
dotnet restore FinShield.slnx
dotnet build FinShield.slnx
dotnet test FinShield.slnx

dotnet run --project FinShield.API/FinShield.API.csproj
```

Apply the existing Entity Framework Core migrations to the configured SQL Server database before using database-backed functionality.

### 3. Run the Angular application

In a separate terminal:

```bash
cd FinShield.Client
npm ci
npm start
```

The development server runs at [http://localhost:4200](http://localhost:4200). The configured development proxy forwards `/api` requests to the local API.

## API overview

| Method | Endpoint | Description |
|---|---|---|
| POST | `/api/auth/register` | Register an account |
| POST | `/api/auth/login` | Authenticate and issue tokens |
| GET | `/api/transactions` | List the authenticated user's transactions |
| POST | `/api/transactions` | Create a transaction and run fraud analysis |
| POST | `/api/transactions/import/csv` | Import transactions from CSV |
| GET | `/api/fraud` | Retrieve the user's fraud alerts |
| PATCH | `/api/fraud/{id}/resolve` | Resolve a fraud alert |
| GET | `/api/insights` | Retrieve saved financial insights |
| POST | `/api/insights/generate` | Generate financial insights |
| GET | `/api/dashboard/summary` | Retrieve dashboard analytics |
| GET | `/api/admin/summary` | Retrieve administrative statistics |
| GET | `/api/admin/users` | List users (Admin only) |
| GET | `/api/admin/alerts` | List system-wide alerts (Admin only) |

## CSV import format

The importer expects these columns:

```csv
Date,Amount,Type,Category,Description,MerchantName
2026-05-01,25000,Income,Salary,May salary,
2026-05-03,1500,Expense,Food & Groceries,Groceries,Woolworths
2026-05-05,900,Expense,Transport,Uber,Uber
```

Dates use the `yyyy-MM-dd` format. The importer supports quoted CSV fields and validates each row before processing.

## Author

**Utlwanang Maropola**

Built as a personal software engineering project to demonstrate full-stack development with Angular and .NET, layered application architecture, relational data access, authentication, automated testing, and continuous integration.
