# Funções dos testes de migração (Remotely v1.73.1 -> Monitaris). Usa: BASE (endereço do servidor).
PY=$(command -v python3 || command -v python)
fail() { echo "::error title=Migração::$1"; exit 1; }
wait_server() {
  for _ in $(seq 1 60); do
    [ "$(curl -s -o /dev/null -w '%{http_code}' "$BASE/Account/Login")" = "200" ] && return 0
    sleep 3
  done
  return 1
}
antiforgery() { "$PY" -c "import re,sys;h=open(sys.argv[1],encoding='utf-8').read();m=re.search(r'<input[^>]*name=\"__RequestVerificationToken\"[^>]*>',h);print(re.search(r'value=\"([^\"]+)\"',m.group(0)).group(1) if m else '')" "$1"; }
register_admin() {
  rm -f jar; curl -s -c jar -b jar "$BASE/Account/Register" -o reg.html
  curl -s -c jar -b jar -o /dev/null -w '%{http_code}' -X POST "$BASE/Account/Register" \
    --data-urlencode "_handler=register" --data-urlencode "__RequestVerificationToken=$(antiforgery reg.html)" \
    --data-urlencode "Input.Email=admin@teste.local" --data-urlencode "Input.Password=Teste@12345" --data-urlencode "Input.ConfirmPassword=Teste@12345"
}
login_admin() {
  rm -f jar; curl -s -c jar -b jar "$BASE/Account/Login" -o login.html
  curl -s -c jar -b jar -o /dev/null -X POST "$BASE/Account/Login" \
    --data-urlencode "_handler=login" --data-urlencode "__RequestVerificationToken=$(antiforgery login.html)" \
    --data-urlencode "Input.Email=admin@teste.local" --data-urlencode "Input.Password=Teste@12345"
  curl -s -b jar -o /dev/null -w '%{http_code}' "$BASE/server-config"
}
query() { "$PY" - "$1" "$2" <<'PYQ'
import sqlite3,sys
c=sqlite3.connect(sys.argv[1],timeout=30)
for r in c.execute(sys.argv[2]): print('|'.join('' if x is None else str(x) for x in r))
PYQ
}
