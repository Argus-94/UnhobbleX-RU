import re, glob, json, sys

FILES = sorted(glob.glob('/workspace/UnhobbleX-ru/panel-src/*.cs'))

def parse_literals(text):
    """Yield (start, end, raw_literal, decoded_value, is_verbatim). Handles verbatim and regular strings, incl. $ prefix."""
    results = []
    i = 0
    n = len(text)
    while i < n:
        c = text[i]
        # line comment
        if c == '/' and i+1 < n and text[i+1] == '/':
            j = text.find('\n', i)
            i = n if j < 0 else j
            continue
        # block comment
        if c == '/' and i+1 < n and text[i+1] == '*':
            j = text.find('*/', i+2)
            i = n if j < 0 else j+2
            continue
        # char literal: skip
        if c == "'":
            j = i+1
            while j < n:
                if text[j] == '\\': j += 2; continue
                if text[j] == "'": break
                j += 1
            i = j+1
            continue
        # string start: optional $ and/or @ then "
        verbatim = False
        prefix_len = 0
        if c == '$' and i+1 < n and text[i+1] == '"':
            prefix_len = 1
        elif c == '@' and i+1 < n and text[i+1] == '"':
            verbatim = True; prefix_len = 1
        elif c == '"' :
            prefix_len = 0
        else:
            i += 1; continue
        start = i
        j = i + prefix_len + 1  # past opening quote
        chars = []
        if verbatim:
            while j < n:
                if text[j] == '"':
                    if j+1 < n and text[j+1] == '"':
                        chars.append('"'); j += 2; continue
                    break
                chars.append(text[j]); j += 1
            end = j+1
        else:
            while j < n:
                ch = text[j]
                if ch == '\\' and j+1 < n:
                    esc = text[j+1]
                    mp = {'n':'\n','r':'\r','t':'\t','\\':'\\','"':'"',"'":"'",'0':'\0','a':'\a','b':'\b','f':'\f','v':'\v'}
                    if esc == 'u' and j+5 < n+1:
                        try:
                            chars.append(chr(int(text[j+2:j+6],16))); j += 6; continue
                        except ValueError: pass
                    if esc == 'x':
                        k = j+2
                        hx = ''
                        while k < n and len(hx) < 4 and text[k] in '0123456789abcdefABCDEF':
                            hx += text[k]; k += 1
                        if hx:
                            chars.append(chr(int(hx,16))); j = k; continue
                    chars.append(mp.get(esc, esc)); j += 2; continue
                if ch == '"': break
                chars.append(ch); j += 1
            end = j+1
        results.append((start, end, text[start:end], ''.join(chars), verbatim))
        i = end
    return results

if __name__ == '__main__':
    for f in FILES:
        text = open(f, encoding='utf-8-sig').read()
        lits = parse_literals(text)
        print(f"{f.split('/')[-1]}: {len(lits)} literals")
