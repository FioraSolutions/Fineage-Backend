"""Recursive-descent parser for the Java subset used by Mobius CT_0 quest scripts.

Nodes are plain tuples ``(kind, ...)`` so the interpreter can pattern-match them cheaply.
Constructs outside the subset raise :class:`Unsupported` with the construct name, which the
generator turns into a ``no-golden`` reason.
"""
from __future__ import annotations

from .javalex import Token, Unsupported, tokenize

ASSIGN_OPS = {"=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", ">>>="}
BIN_PREC = {
    "||": 1, "&&": 2, "|": 3, "^": 4, "&": 5, "==": 6, "!=": 6,
    "<": 7, ">": 7, "<=": 7, ">=": 7, "instanceof": 7, "<<": 8, ">>": 8, ">>>": 8,
    "+": 9, "-": 9, "*": 10, "/": 10, "%": 10,
}
PRIMITIVES = {"int", "long", "short", "byte", "char", "boolean", "double", "float", "void", "var"}
MODIFIERS = {"public", "private", "protected", "static", "final", "abstract", "synchronized", "native",
             "transient", "volatile", "strictfp", "default"}


class Parser:
    def __init__(self, tokens: list[Token]):
        self.t = tokens
        self.i = 0

    # ---- token helpers -------------------------------------------------------------------
    def peek(self, k: int = 0) -> Token:
        return self.t[min(self.i + k, len(self.t) - 1)]

    def at(self, *texts: str) -> bool:
        tok = self.peek()
        return tok[1] in texts

    def at_kind(self, kind: str) -> bool:
        return self.peek()[0] == kind

    def next(self) -> Token:
        tok = self.t[self.i]
        self.i += 1
        return tok

    def expect(self, text: str) -> Token:
        tok = self.peek()
        if tok[1] != text:
            raise Unsupported(f"expected {text!r} but found {tok[1]!r} on line {tok[2]}")
        self.i += 1
        return tok

    def accept(self, text: str) -> bool:
        if self.at(text):
            self.i += 1
            return True
        return False

    def ident(self) -> str:
        tok = self.peek()
        if tok[0] != "id":
            raise Unsupported(f"expected identifier but found {tok[1]!r} on line {tok[2]}")
        self.i += 1
        return tok[1]

    # ---- compilation unit ----------------------------------------------------------------
    def parse_unit(self) -> dict:
        imports: list[str] = []
        while self.at("package", "import"):
            if self.accept("package"):
                name = self.qualified_name()
                self.expect(";")
                continue
            self.expect("import")
            self.accept("static")
            imports.append(self.qualified_name())
            self.expect(";")
        cls = self.parse_class()
        return {"imports": imports, "class": cls}

    def qualified_name(self) -> str:
        parts = [self.ident()]
        while self.accept("."):
            parts.append(self.ident())
        return ".".join(parts)

    def skip_annotations(self) -> None:
        """``@Override`` and friends carry no quest behaviour; drop them."""
        while self.at("@"):
            self.next()
            self.ident()
            while self.accept("."):
                self.ident()
            if self.at("("):
                depth = 0
                while True:
                    tok = self.next()
                    if tok[1] == "(":
                        depth += 1
                    elif tok[1] == ")":
                        depth -= 1
                        if depth == 0:
                            break
                    elif tok[0] == "eof":
                        raise Unsupported("unterminated annotation")

    def parse_class(self) -> dict:
        self.skip_annotations()
        while self.at("final", "public", "abstract", "static"):
            self.next()
            self.skip_annotations()
        self.expect("class")
        name = self.ident()
        ext = None
        if self.accept("extends"):
            ext = self.ident()
        if self.accept("implements"):
            self.ident()
            while self.accept(","):
                self.ident()
        self.expect("{")
        fields: list[dict] = []
        methods: list[dict] = []
        inits: list[list] = []
        while not self.accept("}"):
            self.skip_annotations()
            if self.at("static") and self.peek(1)[1] == "{":
                self.next()
                self.expect("{")
                inits.append(self.parse_block_body())
                continue
            if self.peek()[1] == name and self.peek(1)[1] == "(":
                self.next()
                methods.append(self.parse_method(name))
                continue
            mods = set()
            while self.peek()[1] in MODIFIERS:
                mods.add(self.next()[1])
            if self.at("class") or self.at("enum") or self.at("interface"):
                raise Unsupported(f"nested {self.peek()[1]} declaration")
            if self.peek()[1] == name and self.peek(1)[1] == "(":
                self.next()
                ctor = self.parse_method(name)
                methods.append({"name": "<init>", "params": ctor["params"], "body": ctor["body"],
                                "ctor": True, "mods": mods})
                continue
            typ = self.parse_type()
            if self.peek()[0] == "id" and self.peek(1)[1] == "(":
                mname = self.next()[1]
                methods.append(self.parse_method(mname) | {"mods": mods, "ret": typ})
                continue
            while True:
                fname = self.ident()
                dims = 0
                while self.at("["):
                    self.next()
                    self.expect("]")
                    dims += 1
                init = None
                if self.accept("="):
                    init = self.parse_array_init_or_expr()
                self.expect(";")
                fields.append({"name": fname, "type": typ, "dims": dims, "init": init, "mods": mods})
                if not self.accept(","):
                    break
        return {"name": name, "extends": ext, "fields": fields, "methods": methods, "inits": inits}

    def parse_type(self) -> str:
        tok = self.next()
        if tok[0] == "kw" and tok[1] in PRIMITIVES:
            base = tok[1]
        elif tok[0] == "id":
            base = tok[1]
        elif tok[0] == "kw" and tok[1] == "var":
            base = "var"
        else:
            raise Unsupported(f"expected type but found {tok[1]!r} on line {tok[2]}")
        while self.at(".") and self.peek(1)[0] == "id":
            self.next()
            base += "." + self.ident()
        while self.at("<") and tok[1] not in PRIMITIVES:
            self.skip_generics()
        while self.at("[") and self.peek(1)[1] == "]":
            self.next()
            self.next()
            base += "[]"
        return base

    def skip_generics(self) -> None:
        depth = 0
        while True:
            tok = self.next()
            if tok[1] == "<":
                depth += 1
            elif tok[1] in (">", ">>", ">>>"):
                depth -= len(tok[1])
                if depth == 0:
                    return
                if depth < 0:
                    raise Unsupported("unbalanced generic")
            elif tok[0] == "eof":
                raise Unsupported("unterminated generic")

    def parse_method(self, name: str) -> dict:
        self.expect("(")
        params: list[tuple[str, str]] = []
        if not self.at(")"):
            while True:
                self.accept("final")
                typ = self.parse_type()
                self.accept("...")
                pname = self.ident()
                params.append((typ, pname))
                if not self.accept(","):
                    break
        self.expect(")")
        if self.accept("throws"):
            self.qualified_name()
            while self.accept(","):
                self.qualified_name()
        body = self.parse_block()
        return {"name": name, "params": params, "body": body}

    def parse_array_init_or_expr(self):
        if self.at("{"):
            return self.parse_array_init()
        return self.parse_expr()

    def parse_array_init(self) -> tuple:
        self.expect("{")
        items = []
        while not self.accept("}"):
            items.append(self.parse_array_init_or_expr())
            if not self.accept(","):
                self.expect("}")
                break
        return ("array", items)

    # ---- statements ----------------------------------------------------------------------
    def parse_block(self) -> tuple:
        self.expect("{")
        return ("block", self.parse_block_body())

    def parse_block_body(self) -> list:
        out = []
        while not self.accept("}"):
            out.append(self.parse_stmt())
        return out

    def parse_stmt(self):
        tok = self.peek()
        text = tok[1]
        if text == "{":
            return self.parse_block()
        if text == ":":
            # ``label:`` before a loop (``//@formatter:off`` style leftovers) carries no behaviour.
            self.next()
            return self.parse_stmt()
        if text == ";":
            self.next()
            return ("empty",)
        if text == "if":
            self.next()
            self.expect("(")
            cond = self.parse_expr()
            self.expect(")")
            then = self.parse_stmt()
            other = None
            if self.accept("else"):
                other = self.parse_stmt()
            return ("if", cond, then, other)
        if text == "return":
            self.next()
            if self.accept(";"):
                return ("return", None)
            val = self.parse_expr()
            self.expect(";")
            return ("return", val)
        if text == "break":
            self.next()
            self.accept(";")
            return ("break",)
        if text == "continue":
            self.next()
            self.accept(";")
            return ("continue",)
        if text == "switch":
            return self.parse_switch()
        if text == "while":
            self.next()
            self.expect("(")
            cond = self.parse_expr()
            self.expect(")")
            return ("while", cond, self.parse_stmt())
        if text == "do":
            self.next()
            body = self.parse_stmt()
            self.expect("while")
            self.expect("(")
            cond = self.parse_expr()
            self.expect(")")
            self.expect(";")
            return ("do", body, cond)
        if text == "for":
            return self.parse_for()
        if text == "try":
            raise Unsupported("try/catch")
        if text == "throw":
            raise Unsupported("throw")
        if text == "synchronized":
            raise Unsupported("synchronized statement")
        if tok[0] == "kw" and text in MODIFIERS:
            self.next()
            return self.parse_stmt()
        # local variable declaration vs expression statement
        if self.is_decl_start():
            typ = self.parse_type()
            decls = []
            while True:
                name = self.ident()
                dims = 0
                while self.at("["):
                    self.next()
                    self.expect("]")
                    dims += 1
                init = None
                if self.accept("="):
                    init = self.parse_array_init_or_expr()
                decls.append((name, dims, init))
                if not self.accept(","):
                    break
            self.expect(";")
            return ("decl", typ, decls)
        expr = self.parse_expr()
        self.expect(";")
        return ("expr", expr)

    def is_decl_start(self) -> bool:
        tok = self.peek()
        if tok[0] == "kw" and tok[1] in PRIMITIVES:
            nxt = self.peek(1)
            return nxt[0] == "id" or nxt[1] == "["
        if tok[0] == "kw" and tok[1] == "var":
            return self.peek(1)[0] == "id"
        if tok[0] != "id":
            return False
        if tok[1][0].isupper() and tok[1] not in ("State", "Race", "QuestType", "QuestSound", "NpcStringId",
                                                   "SocialAction", "Quest"):
            nxt = self.peek(1)
            if nxt[0] == "id":
                return True
            if nxt[1] == "[":
                return True
            if nxt[1] == "<":
                # generic type: Foo<Bar> name
                depth = 0
                k = 1
                while True:
                    t = self.peek(k)
                    if t[0] == "eof":
                        return False
                    if t[1] == "<":
                        depth += 1
                    elif t[1] == ">":
                        depth -= 1
                        if depth == 0:
                            follow = self.peek(k + 1)
                            return follow[0] == "id"
                    k += 1
        return False

    def parse_switch(self):
        self.expect("switch")
        self.expect("(")
        subject = self.parse_expr()
        self.expect(")")
        self.expect("{")
        cases: list[tuple[list, list]] = []
        current: tuple[list, list] | None = None
        while not self.accept("}"):
            if self.accept("case"):
                labels = [self.parse_ternary()]
                self.expect(":")
                while self.accept("case"):
                    labels.append(self.parse_ternary())
                    self.expect(":")
                if self.accept("default"):
                    self.expect(":")
                    labels.append(("default",))
                current = (labels, [])
                cases.append(current)
                continue
            if self.accept("default"):
                self.expect(":")
                current = ([("default",)], [])
                cases.append(current)
                continue
            if current is None:
                raise Unsupported("statement before first case label")
            current[1].append(self.parse_stmt())
        return ("switch", subject, cases)

    def parse_for(self):
        self.expect("for")
        self.expect("(")
        if self.is_decl_start() or self.for_each_ahead():
            typ = self.parse_type()
            name = self.ident()
            if self.accept(":"):
                iterable = self.parse_expr()
                self.expect(")")
                return ("foreach", typ, name, iterable, self.parse_stmt())
            self.expect("=")
            init_expr = self.parse_expr()
            self.expect(";")
            init = ("decl", typ, [(name, 0, init_expr)])
        elif self.accept(";"):
            init = ("empty",)
        else:
            init = ("expr", self.parse_expr())
            self.expect(";")
        cond = None if self.at(";") else self.parse_expr()
        self.expect(";")
        update = None if self.at(")") else self.parse_expr_list()
        self.expect(")")
        return ("for", init, cond, update, self.parse_stmt())

    def for_each_ahead(self) -> bool:
        """``for (Type name : iterable)`` — found the type, optional dimension, name, then a colon."""
        if self.peek()[0] != "id" and not (self.peek()[0] == "kw" and self.peek()[1] in PRIMITIVES):
            return False
        k = 1
        if self.peek(k)[1] == "<":
            depth = 0
            while True:
                t = self.peek(k)
                if t[0] == "eof":
                    return False
                if t[1] == "<":
                    depth += 1
                elif t[1] in (">", ">>", ">>>"):
                    depth -= len(t[1])
                    if depth <= 0:
                        k += 1
                        break
                k += 1
        while self.peek(k)[1] == "[" and self.peek(k + 1)[1] == "]":
            k += 2
        if self.peek(k)[0] != "id":
            return False
        return self.peek(k + 1)[1] == ":"

    def parse_expr_list(self) -> tuple:
        items = [self.parse_expr()]
        while self.accept(","):
            items.append(self.parse_expr())
        return ("seq", items)

    # ---- expressions ---------------------------------------------------------------------
    def parse_expr(self):
        lhs = self.parse_ternary()
        tok = self.peek()
        if tok[1] in ASSIGN_OPS:
            op = self.next()[1]
            rhs = self.parse_expr()
            return ("assign", op, lhs, rhs)
        return lhs

    def parse_ternary(self):
        cond = self.parse_binary(1)
        if self.accept("?"):
            then = self.parse_expr()
            self.expect(":")
            other = self.parse_expr()
            return ("cond", cond, then, other)
        return cond

    def parse_binary(self, min_prec: int):
        left = self.parse_unary()
        while True:
            tok = self.peek()
            op = tok[1]
            if tok[0] == "op" and op in BIN_PREC and BIN_PREC[op] >= min_prec:
                self.next()
                prec = BIN_PREC[op]
                right = self.parse_binary(prec + 1)
                left = ("binary", op, left, right)
                continue
            return left

    def parse_unary(self):
        tok = self.peek()
        if tok[1] in ("!", "-", "+", "~", "++", "--"):
            self.next()
            return ("unary", tok[1], self.parse_unary())
        if tok[1] == "(" and self.is_cast():
            self.next()
            typ = self.parse_type()
            self.expect(")")
            if typ in PRIMITIVES:
                return self.parse_unary()
            return self.parse_unary()
        return self.parse_postfix()

    def is_cast(self) -> bool:
        # (Type) expr -- only when the token after the closing paren starts an operand, and the
        # type is a primitive or a capitalised class name (``(Player) creature``, ``(Attackable) wolf``).
        k = 1
        tok = self.peek(k)
        if tok[0] == "kw" and tok[1] in PRIMITIVES:
            pass
        elif tok[0] == "id" and (tok[1][:1].isupper() or tok[1] in PRIMITIVES):
            pass
        elif tok[0] == "kw" and tok[1] in ("var",):
            pass
        else:
            return False
        k += 1
        while self.peek(k)[1] == "[" and self.peek(k + 1)[1] == "]":
            k += 2
        if self.peek(k)[1] != ")":
            return False
        after = self.peek(k + 1)
        return after[0] in ("id", "num", "str") or after[1] in ("(", "!", "~")

    def parse_postfix(self):
        expr = self.parse_primary()
        while True:
            tok = self.peek()
            if tok[1] == ".":
                self.next()
                if self.at("class"):
                    self.next()
                    expr = ("classlit", expr)
                    if self.at(".") and self.peek(1)[0] == "id":
                        continue
                    continue
                name = self.ident()
                if self.at("("):
                    args = self.parse_args()
                    expr = ("call", expr, name, args)
                else:
                    expr = ("field", expr, name)
                continue
            if tok[1] == "[":
                self.next()
                index = self.parse_expr()
                self.expect("]")
                expr = ("index", expr, index)
                continue
            if tok[1] in ("++", "--"):
                self.next()
                expr = ("postfix", tok[1], expr)
                continue
            if tok[1] == "::":
                raise Unsupported("method reference")
            return expr

    def parse_args(self) -> list:
        self.expect("(")
        args = []
        while not self.accept(")"):
            args.append(self.parse_expr())
            if not self.accept(","):
                self.expect(")")
                break
        return args

    def parse_primary(self):
        tok = self.peek()
        kind, text = tok[0], tok[1]
        if kind == "num":
            self.next()
            return ("lit", _number(text))
        if kind == "str":
            self.next()
            return ("lit", text)
        if kind == "char":
            self.next()
            return ("lit", text)
        if text in ("true", "false"):
            self.next()
            return ("lit", text == "true")
        if text == "null":
            self.next()
            return ("lit", None)
        if text == "this":
            self.next()
            return ("this",)
        if text == "super":
            self.next()
            if self.at("("):
                return ("super", None, self.parse_args())
            self.expect(".")
            name = self.ident()
            args = self.parse_args() if self.at("(") else None
            return ("super", name, args)
        if text == "new":
            self.next()
            typ = self.parse_type()
            if self.at("["):
                self.next()
                size = self.parse_expr()
                self.expect("]")
                if self.at("{"):
                    raise Unsupported("new array with size and initializer")
                return ("newarray", typ, size)
            if self.at("{"):
                return self.parse_array_init()
            args = self.parse_args()
            if self.at("{"):
                raise Unsupported("anonymous class")
            return ("new", typ, args)
        if text == "(":
            self.next()
            inner = self.parse_expr()
            self.expect(")")
            return inner
        if kind == "id":
            self.next()
            if self.at("("):
                return ("call", None, text, self.parse_args())
            return ("name", text)
        raise Unsupported(f"unexpected {text!r} in expression on line {tok[2]}")


def _number(text: str):
    t = text.replace("_", "")
    low = t.lower()
    if low.startswith("0x"):
        return int(low.rstrip("l"), 16)
    if low.endswith("l"):
        return int(low[:-1])
    if any(ch in low for ch in ".efd") and not low.startswith("0x"):
        return float(low.rstrip("fFdD"))
    return int(low)


def parse(src: str) -> dict:
    return Parser(tokenize(src)).parse_unit()
