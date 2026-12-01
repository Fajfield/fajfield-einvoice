#!/usr/bin/env sh
# Downloads the official Peppol PINT AE validation rules (Schematron) into tools/rules/pint-ae.
# Source: the OpenPeppol artefacts as packaged in github.com/phax/phive-rules. Re-run to update.
set -e
cd "$(dirname "$0")"
VERSION="${1:-2026.11}"
rm -rf .phive && git clone -q --depth 1 --filter=blob:none --sparse https://github.com/phax/phive-rules.git .phive
(cd .phive && git sparse-checkout set --no-cone "phive-rules-peppol-pint/src/test/resources/external/rule-source/pint-ae/$VERSION/billing/*" "phive-rules-peppol-pint/src/test/resources/external/test-files/pint-ae/$VERSION/billing/*")
mkdir -p rules/pint-ae && rm -f rules/pint-ae/*.sch && rm -rf rules/.compiled
cp .phive/phive-rules-peppol-pint/src/test/resources/external/rule-source/pint-ae/$VERSION/billing/*.sch rules/pint-ae/
rm -rf rules/samples && mkdir -p rules/samples && cp .phive/phive-rules-peppol-pint/src/test/resources/external/test-files/pint-ae/$VERSION/billing/*/*.xml rules/samples/
rm -rf .phive
echo "PINT AE rules and official samples $VERSION in tools/rules. Validate with: python3 tools/validate_pint.py file.xml (needs: pip install saxonche lxml)"
