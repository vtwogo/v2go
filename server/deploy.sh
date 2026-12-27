#!/bin/bash
# Puts the website and the server on Vercel. Needs the Vercel CLI: npm i -g vercel, vercel login.
set -euo pipefail
cd "$(dirname "$0")"
npm test
rm -rf public
cp -R ../website public
find public -name .DS_Store -delete
printf 'User-agent: *\nDisallow: /stats\nDisallow: /api/\n' > public/robots.txt
${VERCEL:-vercel} deploy --prod --yes
