# CSharpDocs

Browse .NET API documentation from an assembly or a NuGet package. CSharpDocs
combines compiler-generated XML documentation with assembly metadata and serves
it as a searchable website.

[Русский](README.RU.md) · [Quick start](#quick-start) · [Options](#options) · [Security](#security-and-data)

## Features

- Browse namespaces, types, and members in an API tree, with a page for each item.
- Search names and descriptions. Spaces require all terms, `|` separates
  alternatives, and quotes match a phrase.
- Read and add Markdown comments; browse all comments at `/all`.
- Optionally expose documentation and comments through an MCP endpoint.
- Run against an XML and DLL pair, a `.nupkg` file, or a package in the local
  NuGet cache.

## Quick start

You need the .NET 11 SDK and a library's XML documentation file and matching
DLL. To generate the XML file when building your own library, add this property
to its project file and rebuild it:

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
Comments are stored in `comments.db` in the current directory by default.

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
| `-db` | `comments.db` | SQLite database for comments |
| `-mcp` | `false` | Enable the Streamable HTTP MCP endpoint at `/mcp` |
| `-mcp-read-only` | `false` | Disable comment creation through MCP |

MCP supports searching documentation and comments, reading an item with its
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

## Security and data

Comments can be added without authentication and are stored with author names
in SQLite. Editing and deletion are disabled by default; setting
`COMMENTS_ADMIN_KEY` enables them using a shared key. Keep the key secret and
use HTTPS.

MCP also has no built-in authentication. Expose the service only behind a TLS
reverse proxy with access control. Read-only MCP prevents writes through MCP;
it does not disable comments through the web interface.

## Build and test

The project targets .NET 11. To publish a Linux x64 Native AOT executable:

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
