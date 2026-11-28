"""Tokenizer for the Java subset used by Mobius CT_0 quest scripts.

Deliberately small: the quest scripts are ordinary straight-line dispatch code (switch/if/ternary over
quest state, cond, race, level, item counts and event names). Anything outside the subset raises
:class:`Unsupported`, and the quest is reported as ``no-golden`` with that construct as the reason
instead of being guessed at.
"""
from __future__ import annotations

import re


class Unsupported(Exception):
    """A construct this oracle cannot model exactly."""


KEYWORDS = {
    "abstract", "assert", "boolean", "break", "byte", "case", "catch", "char", "class", "const",
    "continue", "default", "do", "double", "else", "enum", "extends", "final", "finally", "float",
    "for", "goto", "if", "implements", "import", "instanceof", "int", "interface", "long", "native",
    "new", "package", "private", "protected", "public", "return", "short", "static", "strictfp",
    "super", "switch", "synchronized", "this", "throw", "throws", "transient", "try", "void",
    "volatile", "while", "true", "false", "null", "var",
}

Token = tuple[str, str, int]  # kind, text, line

_OPERATORS = (
    ">>>=", "<<=", ">>=", "...", "->", "::", "++", "--", "&&", "||", "==", "!=", "<=", ">=",
    "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", ">>",
)


def strip_comments(src: str) -> str:
    """Remove comments and string-safe normalise, keeping line count stable."""
    out: list[str] = []
    i = 0
    n = len(src)
    while i < n:
        c = src[i]
        if c == "/" and i + 1 < n and src[i + 1] == "/":
            while i < n and src[i] != "\n":
                i += 1
        elif c == "/" and i + 1 < n and src[i + 1] == "*":
            i += 2
            while i + 1 < n and not (src[i] == "*" and src[i + 1] == "/"):
                if src[i] == "\n":
                    out.append("\n")
                i += 1
            i += 2
        elif c in "\"'":
            quote = c
            out.append(c)
            i += 1
            while i < n and src[i] != quote:
                if src[i] == "\\" and i + 1 < n:
                    out.append(src[i])
                    out.append(src[i + 1])
                    i += 2
                    continue
                if src[i] == "\n":
                    out.append("\n")
                out.append(src[i])
                i += 1
            if i < n:
                out.append(quote)
                i += 1
        else:
            out.append(c)
            i += 1
    return "".join(out)


_IDENT = re.compile(r"[A-Za-z_$][A-Za-z0-9_$]*")
_NUMBER = re.compile(r"0[xX][0-9a-fA-F_]+[lL]?|\d[\d_]*\.\d+(?:[eE][+-]?\d+)?[fFdD]?|\d[\d_]*[lLfFdD]?")


def tokenize(src: str) -> list[Token]:
    src = strip_comments(src)
    tokens: list[Token] = []
    i = 0
    n = len(src)
    line = 1
    while i < n:
        c = src[i]
        if c == "\n":
            line += 1
            i += 1
            continue
        if c in " \t\r":
            i += 1
            continue
        if c == '"':
            j = i + 1
            buf: list[str] = []
            while j < n and src[j] != '"':
                if src[j] == "\\" and j + 1 < n:
                    esc = src[j + 1]
                    buf.append({"n": "\n", "t": "\t", "r": "\r", '"': '"', "\\": "\\", "'": "'"}.get(esc, esc))
                    j += 2
                    continue
                buf.append(src[j])
                j += 1
            tokens.append(("str", "".join(buf), line))
            i = j + 1
            continue
        if c == "'":
            j = i + 1
            if j < n and src[j] == "\\":
                j += 2
            else:
                j += 1
            tokens.append(("char", src[i + 1:j].replace("\\", ""), line))
            i = j + 1
            continue
        m = _IDENT.match(src, i)
        if m:
            word = m.group(0)
            tokens.append(("kw" if word in KEYWORDS else "id", word, line))
            i = m.end()
            continue
        m = _NUMBER.match(src, i)
        if m and (c.isdigit() or (c == "." and i + 1 < n and src[i + 1].isdigit())):
            tokens.append(("num", m.group(0), line))
            i = m.end()
            continue
        for op in _OPERATORS:
            if src.startswith(op, i):
                tokens.append(("op", op, line))
                i += len(op)
                break
        else:
            if c in "{}()[];,.?:=+-*/%<>!&|^~@":
                tokens.append(("op", c, line))
                i += 1
            else:
                raise Unsupported(f"token {c!r} on line {line}")
    tokens.append(("eof", "", line))
    return tokens
