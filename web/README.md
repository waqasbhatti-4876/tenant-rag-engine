# TenantRAG web app

Angular 22, Tailwind CSS 4, no component library: the app's own UI kit is in `src/app/shared/ui`.

## Run locally

Start the Api first (`dotnet run --project src/Api` from the repo root, port 5080), then:

```powershell
npm install
npm start          # http://localhost:4200, /api and /hubs are proxied to the Api (proxy.conf.json)
```

## Scripts

| Script | What it does |
|---|---|
| `npm start` | Dev server with hot reload |
| `npm test` | Unit tests (Vitest), watching; `npm test -- --watch=false` runs once |
| `npm run build` | Production build into `dist/web` |
| `npm run api:types` | Regenerates `src/app/core/api/schema.d.ts` from the running Api's OpenAPI document |
| `npm run format` | Prettier on `src/` |

Run `npm run api:types` after changing an Api endpoint or its request/response records, and commit
the regenerated file with that change.

## Folders (06 §6)

| Folder | What goes there |
|---|---|
| `core/` | Singletons: auth, interceptors, guards, generated API types |
| `shared/ui/` | The UI kit: button, input, form field, card, alert, spinner. Features use these, never their own control styles |
| `layout/` | The shell around signed-in pages (header, navigation) |
| `features/` | One folder per screen: auth, documents, chat… |

Colours, fonts and radii are design tokens in `src/styles.css` (`@theme`): use `bg-brand-600`,
`text-ink-muted`, `border-line`…, not raw colours.