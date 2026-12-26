# FinShield – AI-Powered Financial Fraud & Spending Insights Platform

A full-stack fintech web application for transaction analytics, anomaly/fraud detection, and AI-generated financial insights. Built with **Angular 19**, **TypeScript**, **ASP.NET Core 10 Web API**, and **C#**.

---

## Overview

FinShield simulates a lightweight banking analytics platform where users can manage transactions, receive intelligent spending insights, and get alerted to suspicious financial activity — all backed by a layered API.

---

## Tech Stack

| Layer | Technology |
|---|---|
| Frontend | Angular 19, TypeScript, Angular Material |
| Backend | ASP.NET Core 10 Web API, C# |
| ORM | Entity Framework Core 10 |
| Database | SQL Server |
| Auth | JWT Bearer Tokens, role-based access (User / Admin) |
| Architecture | Core / Infrastructure / API |
| Detection | Rule-based anomaly engine + Z-score outlier detection |
| Testing | xUnit, .NET test SDK |
| CI | GitHub Actions |

---

## Features

### User Features
- **Authentication** — Register/login with JWT auth; roles: `User`, `Admin`
- **Transaction Management** — Add, edit, delete transactions; CSV bulk import
- **Spending Analytics Dashboard** — Monthly trends, category breakdown, savings rate
- **Fraud & Anomaly Alerts** — Suspicious transaction flagging
- **Financial Insights** — Rule-based spending analysis

### Admin Features
- View system-wide stats (total users, transactions, flagged alerts)
- Monitor and resolve flagged transactions across all users
- Suspend and activate user accounts

---

## Anomaly Detection Engine

The `FraudDetectionService` scores expense transactions across five rules:

| Rule | Trigger |
|---|---|
| Large Transaction | Amount exceeds 3× the user's 30-day average |
| Spending Spike | Same-category spending is more than 200% of the previous month's spend |
| Velocity Check | At least 5 prior transactions within 10 minutes |
| Unusual Hour | Transaction between 01:00 and 04:00 local time |
| Z-Score Outlier | Amount exceeds 2.5 standard deviations above the user's historical mean |

Each rule contributes to a composite risk score (0–100). A score of 40 or higher is considered suspicious.

---

## Automated Testing

The backend test project is `FinShield.Tests` and uses **xUnit**. Current unit tests cover:
- Income transactions bypass fraud analysis and do not query transaction history.
- Expenses with no historical baseline return a zero risk score.
- Large statistical outliers trigger the large-transaction and Z-score rules and cross the suspicious threshold.

Run the test suite locally:

```bash
dotnet test FinShield.slnx --configuration Release
```

## Continuous Integration

The GitHub Actions workflow at `.github/workflows/ci.yml` runs on pushes and pull requests targeting `main`. It restores dependencies, builds the .NET 10 solution in Release mode, and runs the automated tests.

---

## Project Structure

```
FinShield/
├── .github/workflows/ci.yml
├── FinShield.API/
├── FinShield.Core/
├── FinShield.Infrastructure/
├── FinShield.Tests/
│   └── FraudDetectionServiceTests.cs
├── FinShield.Client/
├── FinShield.slnx
└── README.md
```

---

## Getting Started

### Prerequisites
- .NET 10 SDK
- Node.js 20+
- Angular CLI: `npm install -g @angular/cli`
- SQL Server

### Backend Configuration

The API reads its database connection string and JWT settings from configuration. Do not commit signing keys or production connection strings.

Set these environment variables before running the API:

- `ConnectionStrings__DefaultConnection` — SQL Server connection string.
- `Jwt__Key` — securely generated signing key of at least 32 characters.
- `Jwt__Issuer` — `finshield-api`.
- `Jwt__Audience` — `finshield-client`.

For local development, use .NET User Secrets or environment variables rather than tracked JSON files.

### Backend Setup

```bash
dotnet restore FinShield.slnx
dotnet build FinShield.slnx
dotnet test FinShield.slnx

# Run the API
dotnet run --project FinShield.API/FinShield.API.csproj
```

Apply the existing EF Core migrations to your configured SQL Server database before using database-backed endpoints.

### Frontend Setup

```bash
cd FinShield.Client
npm install
ng serve --proxy-config proxy.conf.json
# App → http://localhost:4200
```

---

## API Endpoints

| Method | Endpoint | Description |
|---|---|---|
| POST | `/api/auth/register` | Create account |
| POST | `/api/auth/login` | Get JWT token |
| GET | `/api/transactions` | List user transactions |
| POST | `/api/transactions` | Add transaction + run fraud detection |
| POST | `/api/transactions/import/csv` | Bulk import from CSV |
| GET | `/api/fraud` | Get user fraud alerts |
| PATCH | `/api/fraud/{id}/resolve` | Resolve an alert |
| GET | `/api/insights` | Get saved insights |
| POST | `/api/insights/generate` | Regenerate insights |
| GET | `/api/dashboard/summary` | Dashboard analytics |
| GET | `/api/admin/summary` | Admin system stats |
| GET | `/api/admin/users` | All users (Admin only) |
| GET | `/api/admin/alerts` | All fraud alerts (Admin only) |

---

## CSV Import Format

```csv
Date,Amount,Type,Category,Description,MerchantName
2026-05-01,25000,Income,Salary,May salary,
2026-05-03,1500,Expense,Food & Groceries,Groceries,Woolworths
2026-05-05,900,Expense,Transport,Uber,Uber
```

---

## Author

Built as a personal project to demonstrate full-stack .NET and Angular development, layered architecture, automated testing, and CI.
