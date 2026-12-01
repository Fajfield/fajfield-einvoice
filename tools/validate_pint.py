"""Validate UBL files against the official PINT AE schematrons (shared PINT rules + UAE rules) with Saxon.
Usage: validate_pint.py file.xml [more.xml ...]   (env PINT_RULES = folder with the .sch files)"""
import os, sys
from pathlib import Path
from saxonche import PySaxonProcessor
sys.path.insert(0, str(Path(__file__).parent))
from sch2xsl import compile_sch

RULES = Path(os.environ.get('PINT_RULES', str(Path(__file__).parent / 'rules' / 'pint-ae')))
cache = Path(__file__).parent / 'rules' / '.compiled'; cache.mkdir(parents=True, exist_ok=True)

def run(files):
    total = 0
    with PySaxonProcessor(license=False) as proc:
        xp = proc.new_xslt30_processor()
        sheets = []
        for sch in sorted(RULES.glob('*.sch')):
            x = cache / (sch.stem + '.xsl')
            if not x.exists() or x.stat().st_mtime < sch.stat().st_mtime:
                x.write_text(compile_sch(sch))
            sheets.append(xp.compile_stylesheet(stylesheet_file=str(x)))
        for f in files:
            errs, warns = [], []
            for s in sheets:
                res = s.transform_to_string(source_file=str(Path(f).resolve())) or ''
                for line in res.splitlines():
                    flag, rid, loc, msg = (line.split('\t') + ['', '', '', ''])[:4]
                    (warns if flag == 'warning' else errs).append(f'{rid}: {msg}  @ {loc}')
            print(f'{"VALID  " if not errs else "INVALID"} {Path(f).name}  ({len(errs)} errors, {len(warns)} warnings)')
            for e in errs: print('   x', e[:260])
            for w in warns: print('   !', w[:260])
            total += len(errs)
    return total

if __name__ == '__main__':
    sys.exit(1 if run(sys.argv[1:]) else 0)
