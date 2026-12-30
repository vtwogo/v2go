# V2Go database

A free [Supabase](https://supabase.com) project keeps the short codes, counts the users and helps to make accounts for free WARP. The app calls it directly; there is no server in between. Its address is `Address` in `src/V2Go.Core/UsageCount.cs`, its publishable key is `Key` in `src/V2Go.Core/Backend.cs`. The key is public and only opens the five functions in `setup.sql`; the tables can't be reached with it.

**Short codes.** The config arrives encrypted and stops working after one hour. The key is made from the code itself and is never sent. Each IP address can make 20 requests a minute; only a hash of the address is kept, for a few minutes.

**Users.** Once a day, while connected, the app sends a random number and the type of system. Only a hash of the number is kept.

**Free WARP.** On networks that block Cloudflare's address for accounts, `warp_account` asks Cloudflare in place of the app (with the `http` extension of Postgres). It gets the public key of the device and hands back the settings of the account; neither is kept. Each IP address can ask 3 times a minute, and all together 1000 times a day.

## Setup

1. Make a project, paste `setup.sql` into the **SQL Editor** and run it. It can be run again after a change.
2. Choose the password for the number of users, in the same editor: `select private.set_password('at least 12 letters');`
3. Write the address and the publishable key of the project in the two files above. With an empty address nothing is sent, and configs are shared with a long code.

In the app, tap the version at the end of the settings five times and enter the password to see the numbers. `select * from private.stats;` shows them in the SQL Editor.

Free projects pause after a week without use.
