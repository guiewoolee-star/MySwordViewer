# -*- coding: utf-8 -*-
import re, sys

lines = open('Lang.cs', encoding='utf-8').read().split('\n')
entries = []
i = 0
while i < len(lines):
    m = re.match(r'\s*\["([^"]+)"\]\s*=\s*new\[\]\s*\{', lines[i])
    if m:
        key = m.group(1)
        buf = lines[i]
        j = i
        while '},' not in buf and j + 1 < len(lines):
            j += 1
            buf += '\n' + lines[j]
        strs = re.findall(r'"((?:[^"\\]|\\.)*)"', buf)
        # strings[0]=key? No: key is in [...], then array strings follow
        arr = strs[1:] if strs and strs[0] == key else strs
        if len(arr) >= 2:
            ko = arr[1].replace('\\"', '"').replace("\\'", "'").replace('\\n', '\n')
            entries.append((key, ko))
        i = j
    i += 1

out = open('ko_strings.txt', 'w', encoding='utf-8')
out.write(f'# {len(entries)} keys\n')
for k, v in entries:
    out.write(f'{k}\t{v}\n')
out.close()
print(len(entries))
