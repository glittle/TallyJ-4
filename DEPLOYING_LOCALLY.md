# Deploying TallyJ Locally

This guide describes how to set up a local deployment of TallyJ 4 for testing or production use on a local web server. This is **not** for development - see `README.md` for development setup.

Hosted UAT is not this guide. It runs on Azure App Service (Linux) at https://uat.v4.tallyj.com. See `docs/DEPLOYMENT.md`. Self-hosting on IIS or Linux is what follows.

## Prerequisites

- **Operating System**: Windows Server 2019+ or Linux (Ubuntu 20.04+)
- **.NET Runtime**: .NET 10.0 or later
- **Database**: SQL Server 2019+ or SQL Server Express
- **Web Server**: IIS (Windows) or nginx/Apache (Linux)

## Database Setup

Install SQL Server Express and create a database named `TallyJ4`. Grant access to your application user.

## Application Deployment

### 1. Publish Backend

```bash
cd backend
dotnet publish Backend.csproj -c Release -o ../publish/backend
```

### 2. Build Frontend

```bash
cd frontend
npm ci
npm run build
```

For a self-hosted UAT site, point Open Graph URLs at UAT before copying (see `docs/DEPLOYMENT.md`):

```bash
cd frontend
node scripts/set-og-origin.mjs https://uat.v4.tallyj.com dist/index.html
```

### 3. Copy Frontend to Backend

The backend serves the frontend from `wwwroot` next to `Backend.dll`.

**Windows:**
```cmd
xcopy /E /I frontend\dist publish\backend\wwwroot\
```

**Linux/macOS:**
```bash
mkdir -p publish/backend/wwwroot
cp -a frontend/dist/. publish/backend/wwwroot/
```

### 4. Configure Environment

Create `appsettings.Production.json` in `publish/backend/`:

```json
{
  "ConnectionStrings": {
    "TallyJ4": "Server=localhost\\SQLEXPRESS;Database=TallyJ4;Trusted_Connection=True;TrustServerCertificate=True"
  },
  "Jwt": {
    "Key": "your-secure-random-key-here-minimum-32-chars",
    "Issuer": "https://your-domain.com",
    "Audience": "https://your-domain.com"
  },
  "ClientEnv": {
    "frontendUrl": "https://your-domain.com",
    "apiUrl": "https://your-domain.com"
  }
}
```

### 5. Run Database Migrations

Start the published application once to apply migrations automatically:

```bash
cd publish/backend
dotnet Backend.dll
```

The process listens before migrations finish. Wait until `GET /api/Public/health` returns 200 (`data.status` is `healthy`), then stop it (Ctrl+C). A 503 with `data.status` `starting` means migrate/seed is still running.

### 6. Host the Application

**Windows with IIS:**
1. Copy `publish/backend/` to your IIS wwwroot folder
2. Create an application pool with .NET CLR Version: No Managed Code (.NET Core)
3. Configure the site to point to the folder
4. Before the first deploy that includes the warmup entry in `web.config`, install the IIS Application Initialization feature, set the pool Start Mode to AlwaysRunning, set Idle Time-out to 0, and set the site Preload Enabled to True. Steps are in `docs/DEPLOYMENT.md` (Cold start). Without the feature, IIS can reject the site with 500.19.

**Linux with nginx:**
1. Copy `publish/backend/` to `/var/www/tallyj4/`
2. Configure nginx as reverse proxy:

```nginx
server {
    listen 80;
    server_name your-domain.com;
    location / {
        proxy_pass http://localhost:5000;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
    }
}
```

3. Start the app: `cd /var/www/tallyj4 && dotnet Backend.dll`

### 7. Configure Web Server

Ensure the web server:
- Forwards requests to the backend (default port 5000)
- Serves static files from `wwwroot/` (the app does this itself; the reverse proxy forwards to the process)
- Enables HTTPS/TLS
- Sets appropriate CORS headers

## Verification

1. Access the application at your configured URL
2. Create the first teller/admin by signing in with Google (open email/password register is disabled). Development seeding can also create sample users. Existing local accounts can still log in with a password.

3. Log in and create a test election
4. Verify ballot entry and tallying work

## Security Notes

- Change default passwords immediately
- Use strong JWT keys (minimum 32 characters)
- Enable HTTPS in production
- Configure proper database permissions
- Set up regular backups

## Troubleshooting

- **Database connection fails**: Verify connection string and SQL Server status
- **Frontend not loading**: Check `wwwroot/` exists next to `Backend.dll` and has `index.html`
- **Authentication issues**: Check Swagger at `/swagger` for API testing
- **App won't start**: Ensure .NET 10 runtime is installed

For detailed configuration options, see `docs/DEPLOYMENT.md`.