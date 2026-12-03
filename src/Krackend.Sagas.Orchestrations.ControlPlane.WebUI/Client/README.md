# Control-plane artifact JSON viewer

The artifact preview ships a local, read-only CodeMirror bundle. Hosts do not
need Node.js or a CDN to serve it. To update the bundle, run `npm ci` and
`npm run build` in this directory, then commit the generated files in
`wwwroot/js` together with the lockfile.
