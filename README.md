# CSharpDocs

[![CI](https://github.com/fidarit/CSharpDocs/actions/workflows/publish-image.yml/badge.svg)](https://github.com/fidarit/CSharpDocs/actions/workflows/publish-image.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

Browse .NET API documentation from an assembly or a NuGet package. CSharpDocs
combines compiler-generated XML documentation with assembly metadata and serves
it as a searchable website.

[Русский](README.RU.md) · [Quick start](#quick-start) · [Options](#options) · [Security](#security-and-data)

## Screenshots

![CSharpDocs home page](docs/screenshots/home.png)

![Newtonsoft.Json JsonConvert API type page](docs/screenshots/api-type.png)

## Features

- Browse namespaces, types, and members in an API tree, with a page for each item.
- Search names and descriptions. Spaces require all terms, `|` separates
  alternatives, and quotes match a phrase.
- Interface languages: English, Russian, and Spanish.
- Optionally read and add Markdown comments; browse all comments at `/all`.
- Optionally expose documentation and comments through an MCP endpoint.
- Run against an XML and DLL pair, a `.nupkg` file, or a package in the local
  NuGet cache.

## How it works

CSharpDocs reads descriptions from the compiler-generated XML file and API
structure from the matching DLL's metadata. It builds an in-memory model and
serves a page for each documented element. When enabled, comments are stored in
a local SQLite database; the source assembly is read as metadata.

## Requirements

- The .NET 11 SDK to build and run from source, or Docker to build and run the
  container image.
- A .NET assembly and its matching XML documentation, or a NuGet package
  containing both under `lib/<tfm>/`.

## Quick start

Try CSharpDocs with Newtonsoft.Json 13.0.4, a popular MIT-licensed library.
From the repository root, download the package and start the server (the
following commands require `curl`):

```bash
curl -fL https://api.nuget.org/v3-flatcontainer/newtonsoft.json/13.0.4/newtonsoft.json.13.0.4.nupkg -o Newtonsoft.Json.13.0.4.nupkg
dotnet run --project CSharpDocs -- -nupkg ../Newtonsoft.Json.13.0.4.nupkg
```

Open <http://localhost:8080> and browse the API. Press Ctrl+C to stop the server.
Newtonsoft.Json is licensed under the [MIT License](https://github.com/JamesNK/Newtonsoft.Json/blob/master/LICENSE.md).

### Use your own library

To generate an XML documentation file when building your own library, add this
property to its project file and rebuild it:

```xml
<PropertyGroup>
  <GenerateDocumentationFile>true</GenerateDocumentationFile>
</PropertyGroup>
```

Clone this repository, then run CSharpDocs from its root directory:

```bash
dotnet run --project CSharpDocs -- -xml path/to/MyLibrary.xml
```

CSharpDocs looks for `MyLibrary.dll` alongside the XML file. Use
`-dll path/to/MyLibrary.dll` if it is elsewhere. Open
<http://localhost:8080> to browse the API. Press Ctrl+C to stop the server.

Alternatively, provide a NuGet package file or search your local NuGet cache:

```bash
dotnet run --project CSharpDocs -- -nupkg path/to/MyLibrary.1.2.3.nupkg
dotnet run --project CSharpDocs -- -package MyLibrary
```

For a package, CSharpDocs reads XML and DLL files from `lib/<tfm>/`.
The cache lookup looks for an already downloaded `.nupkg`; it does not download
the package. `API_PACKAGE=MyLibrary` can be used instead of `-package MyLibrary`.

## Options

| Flag | Default | Description |
| --- | --- | --- |
| `-urls` | `http://localhost:8080` | Listening address; also configurable with `ASPNETCORE_URLS` |
| `-xml` | — | XML documentation file |
| `-dll` | Next to the XML file | Matching assembly |
| `-nupkg` | — | NuGet package file |
| `-package` | `API_PACKAGE` | Package ID to look up in the local NuGet cache |
| `-title` | `API Docs` | Site title |
| `-version` | Detected from source path | Displayed version |
| `-language` | `en` | Default interface language: `ru`, `en`, or `es`; also configurable with `UI_LANGUAGE` |
| `-comments` | `false` | Enable comments; also configurable with `COMMENTS_ENABLED=true` |
| `-db` | `comments.db` | SQLite database for comments when enabled |
| `-mcp` | `false` | Enable the Streamable HTTP MCP endpoint at `/mcp` |
| `-mcp-read-only` | `false` | Disable comment creation through MCP |

The interface and application startup messages use the configured language; library
documentation and user comments are not translated.

Comments are disabled by default. Pass `-comments` or set `COMMENTS_ENABLED=true`
to enable them. Existing databases remain untouched while comments are disabled.

When comments are enabled, MCP supports searching documentation and comments, reading an item with its
comments, and reading comments separately. It also supports adding comments
unless read-only mode is enabled. For example, use `-mcp -mcp-read-only` to
enable read-only access. The equivalent environment variables are
`MCP_ENABLED=true` and `MCP_READ_ONLY=true`.

## Docker

Build the image from the repository root and mount a directory containing a
matching XML and DLL pair:

```bash
docker build -t csharpdocs .
docker run --rm -p 8080:8080 \
  -v "$PWD:/src:ro" -v csharpdocs-data:/data \
  csharpdocs -xml /src/MyLibrary.xml -db /data/comments.db
```

Place `MyLibrary.xml` and `MyLibrary.dll` in the current directory, or adjust
the mount and paths. Open <http://localhost:8080>. The named volume keeps
comments between container runs.

To use a package instead, mount its directory and replace the arguments with
`-nupkg /src/MyLibrary.1.2.3.nupkg -db /data/comments.db`. When supplying
arguments to the image, include `-db /data/comments.db` to keep comments in
the volume.

### Published images and updates

The CI workflow publishes `ghcr.io/fidarit/csharpdocs` for `linux/amd64`.
The default branch uses the `edge` tag. Release tags use the form `v1.2.3`;
stable releases can also update `latest` and the major-version alias, such as
`v1`. Prereleases use their exact tag, for example `v1.2.3-rc.1`. Check
[Releases](https://github.com/fidarit/CSharpDocs/releases) for available
versions before choosing a tag. Pin an exact release tag for repeatable deployments.

For example, after a stable release is available, replace `v1.2.3` below with
an available release tag:

```bash
docker pull ghcr.io/fidarit/csharpdocs:v1.2.3
docker run --rm -p 8080:8080 \
  -v "$PWD:/src:ro" -v csharpdocs-data:/data \
  ghcr.io/fidarit/csharpdocs:v1.2.3 -xml /src/MyLibrary.xml -db /data/comments.db
```

## Security and data

When enabled, comments can be added without authentication and are stored with author names
in SQLite. Editing and deletion are disabled by default; setting
`COMMENTS_ADMIN_KEY` enables them using a shared key. Keep the key secret and
use HTTPS.

MCP also has no built-in authentication. Expose the service only behind a TLS
reverse proxy with access control. Read-only MCP prevents writes through MCP;
it does not disable comments through the web interface.

## Limitations

- An XML documentation file and a corresponding assembly are required. The
  NuGet package reader looks under `lib/`; packages without both files there
  cannot be used directly.
- The package reader currently chooses XML and DLL entries independently.
  Packages with multiple assemblies or target frameworks may select a pair
  that does not match; use `-xml` and `-dll` to select the files explicitly.
- The Docker image currently targets Linux x64.
- Adding comments does not require authentication. Editing and deletion use a
  shared admin key when configured. Protect public deployments with access
  controls and plan for comment storage.

## Troubleshooting

- **A DLL cannot be found:** put it next to the XML file with the same base
  name, or provide its path with `-dll`.
- **A package is not found:** provide a `.nupkg` with `-nupkg`, or verify that
  the package exists in the local NuGet cache. For containers, mount the files
  into the container and use the container paths.
- **Comments disappear after restarting a container:** mount a persistent
  volume and point `-db` to a file inside it, as in the Docker example.
- **MCP is unavailable:** enable it with `-mcp` or `MCP_ENABLED=true` and
  connect to `/mcp` using Streamable HTTP.

## Build and test

To publish a Linux x64 Native AOT executable:

```bash
dotnet publish CSharpDocs -c Release -r linux-x64
```

Native AOT publishing requires the platform toolchain, including `clang` and
`zlib1g-dev` on supported Debian-based systems.

Run the tests with:

```bash
dotnet test CSharpDocs.Tests
```

Some tests require a sample assembly and are skipped without one. To include
them, set `CSHARPDOCS_XML` to the sample's XML documentation path; its matching
DLL must be alongside it:

```bash
CSHARPDOCS_XML=path/to/MyLibrary.xml dotnet test CSharpDocs.Tests
```

## License

[MIT](LICENSE)
