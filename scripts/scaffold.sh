#!/usr/bin/env bash
# Generates a module's entity classes and database context from the database.
#   scripts/scaffold.sh <Module>        for example: scripts/scaffold.sh Manufacturing
# Reads src/Erp.<Module>/Data/tables.txt and replaces everything in src/Erp.<Module>/Data/Generated/.
# Run the migrator first, so the database matches the SQL files. Uses ERP_DB_CONNECTION, or else the
# docker compose database. Never edit the generated files: put your own code in partial classes outside Generated/.
# If the API doesn't build, set SCAFFOLD_NO_BUILD=1 to use its last build.
set -euo pipefail
cd "$(dirname "$0")/.."

module="${1:?Usage: scripts/scaffold.sh <Module>, for example Manufacturing}"
project="src/Erp.$module"
list="$project/Data/tables.txt"
[ -f "$list" ] || { echo "Missing $list: list the schemas and tables the module maps." >&2; exit 2; }

connection="${ERP_DB_CONNECTION:-Host=localhost;Port=5433;Database=erp;Username=erp;Password=erp_local}"

# tables.txt: "schema <name>" maps every table in a schema the module owns,
# "table <schema>.<name>" maps one table the module only reads. # starts a comment.
selection=()
while read -r kind name _; do
    case "$kind" in
        ''|'#'*) ;;
        schema) selection+=(--schema "$name") ;;
        table) selection+=(--table "$name") ;;
        *) echo "$list: unknown line '$kind $name'" >&2; exit 2 ;;
    esac
done < "$list"

# Generate next to the old files and swap at the end: dotnet ef first builds the API, which needs the old ones.
fresh="$project/Data/Generated.new"
rm -rf "$fresh"
trap 'rm -rf "$fresh"' EXIT
dotnet tool restore > /dev/null
dotnet restore src/Erp.Api > /dev/null # dotnet ef reads the module's project before it builds anything
dotnet ef dbcontext scaffold "$connection" Npgsql.EntityFrameworkCore.PostgreSQL \
    --project "$project" --startup-project src/Erp.Api ${SCAFFOLD_NO_BUILD:+--no-build} \
    --context "${module}DbContext" --context-dir Data/Generated.new --output-dir Data/Generated.new \
    --namespace "Erp.$module.Data" --context-namespace "Erp.$module.Data" \
    --no-onconfiguring --force "${selection[@]}"
# The EF templates write a byte order mark and Windows line endings; the repository uses neither (.editorconfig).
perl -pi -e 's/^\xEF\xBB\xBF// if $. == 1; s/\r$//; close ARGV if eof' "$fresh"/*.cs
rm -rf "$project/Data/Generated"
mv "$fresh" "$project/Data/Generated"
echo "Generated $project/Data/Generated from $list."
