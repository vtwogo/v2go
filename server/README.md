# V2Go website and server

The main address (`https://v2go.vercel.app`) is the landing page, which comes from the `website` folder. The user statistics are at `/stats`.

Once a day, while connected, the app sends a random number and the type of system (Mac, Windows or Android) to `/api/ping`. The `/stats` page shows the number of users behind a password. The random numbers cannot be read back from the database (HyperLogLog), and this code does not store IP addresses with them. Vercel's own logs may show the IP of the request, which is the IP of the VPN server.

## Short codes

A config shared with an 8-letter code arrives at `/api/code` encrypted and is deleted after one hour. The key is made from the code itself and is never sent to the server. Each IP can make 20 requests a minute, and its counter is kept for one minute.

The person receiving the code has no VPN yet, so the project's address must open without one. If `vercel.app` does not open for your users, connect your own domain to the project.

## Setup

1. Run `vercel link` in this folder to connect it to a Vercel project.
2. In the **Storage** tab, create an Upstash for Redis database and connect it to the project.
3. In **Settings → Environment Variables**, set a long random `STATS_PASSWORD`, then run `./deploy.sh`.
4. Write the project's address in `Address` in `src/V2Go.Core/UsageCount.cs` and build the app. While it is empty, the app sends nothing, the option is not in the settings, and configs are shared with a long code.

After any change in `website` or in this folder, `./deploy.sh` publishes both. A sign-in to the statistics page lasts 30 days, and changing the password signs everyone out. Each IP can try the password 10 times in 10 minutes.

The counting address is public, so anyone who knows it can raise the numbers with made-up requests. If that happens, add a rate limit for `/api/ping` in the Vercel Firewall.

```bash
npm test          # no packages needed
npm run preview   # http://localhost:3000 with made-up numbers, password: demo
```
