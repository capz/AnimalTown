"""Integration check for an isolated local server and its disposable PGDATABASE."""
import hashlib
import http.client
import json
import secrets
import subprocess
import uuid
from concurrent.futures import ThreadPoolExecutor


def request(token, method, path, body=None, expected=200):
    client = http.client.HTTPConnection("127.0.0.1", 5189, timeout=30)
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    client.request(method, "/v1/" + path, json.dumps(body) if body else None, headers)
    response = client.getresponse()
    content = response.read()
    client.close()
    statuses = expected if isinstance(expected, tuple) else (expected,)
    assert response.status in statuses, (method, path, response.status, content[:120])
    return json.loads(content)


def sql(statement):
    return subprocess.check_output(["psql", "-XqAt", "-v", "ON_ERROR_STOP=1"],
                                   input=statement, text=True).strip()


def fixture():
    name = secrets.token_hex(7)
    registered = request(None, "POST", "auth/register", {"name": name, "password": secrets.token_hex()})
    player = registered["id"]
    town = secrets.token_hex(8).upper()
    device = "d2_" + secrets.token_hex(32)
    digest = hashlib.sha256(device.encode()).hexdigest().upper()
    sql(f"""
        INSERT INTO initial_town_imports(player,town_identity,fingerprint,revision,save_commit,save_records)
        SELECT id,'{town}','test',1,''::bytea,ARRAY[town_data,house_positions,shop_states,player_villager,
        player_villager2,player_villager3,player_villager4] FROM players WHERE id='{player}';
        INSERT INTO devices(id,player,town_identity,access_hash,refresh_hash,access_expires,expires)
        VALUES(gen_random_uuid(),'{player}','{town}','{digest}','{uuid.uuid4()}',now()+'1 hour',now()+'1 hour');
    """)
    return player, town, device, registered["token"]


def check():
    path = "online/towns"
    inbox = path + "/requests"
    host, h, owner, account = fixture()
    guest, g, traveller, other = fixture()
    legacy = "".join(secrets.choice("ABCDEFGHJKLMNPQRSTUVWXYZ") for _ in range(8))
    sql(f"INSERT INTO town_visit_codes(town,code) VALUES('{h}','{legacy}')")
    hc = request(owner, "GET", path)["code"]
    gc = request(traveller, "GET", path)["code"]
    assert hc != gc and all(len(code) == 4 and code.isascii() and code.isalnum() for code in (hc, gc))
    assert request(owner, "GET", path)["code"] == hc
    request(account, "GET", path, expected=401)
    request(account, "GET", inbox, expected=401)
    request(owner, "POST", path, {"code": hc}, 404)
    request(owner, "POST", path, {"code": "X-4Q"}, 400)
    if hc.swapcase() != hc:
        request(traveller, "POST", path + "/lookup", {"code": hc.swapcase()}, 404)
    # Preview via the old code returns the short code without sending anything.
    preview = request(traveller, "POST", path + "/lookup", {"code": (legacy[:4]+"-"+legacy[4:]).lower()})
    assert preview["id"] == host and preview["code"] == hc and "name" in preview
    assert request(owner, "GET", path)["requests"] == 0
    assert request(traveller, "GET", path)["count"] == 0
    request(owner, "POST", "online/gate/open")
    request(account, "POST", "friends/" + guest)
    request(other, "POST", "friends/" + host)
    request(traveller, "POST", "online/visits", {"host": host}, 403)
    assert request(traveller, "POST", path, {"code": hc})["name"] == preview["name"]
    assert request(traveller, "POST", path, {"code": hc}, 409)["error"] == "request-sent"
    assert request(owner, "POST", path, {"code": gc}, 409)["error"] == "request-received"
    assert request(owner, "GET", path)["requests"] == 1
    incoming = request(owner, "GET", inbox)
    assert not incoming["more"] and len(incoming["towns"]) == 1
    sender = incoming["towns"][0]
    assert sender["code"] == gc and "name" in sender
    answer = inbox + "/" + sender["id"]
    # The sender cannot accept on behalf of the receiving town.
    request(traveller, "POST", answer + "/accept", expected=404)
    request(owner, "PUT", "online/social/blocks/" + guest)
    assert request(owner, "GET", path)["requests"] == 0
    assert not request(owner, "GET", inbox)["towns"]
    request(owner, "POST", answer + "/accept", expected=404)
    request(owner, "DELETE", "online/social/blocks/" + guest)
    request(owner, "POST", answer + "/decline")
    assert request(traveller, "GET", path)["count"] == 0
    assert request(owner, "POST", answer + "/accept", expected=404)["error"] == "request-unavailable"

    preview = request(traveller, "POST", path + "/lookup", {"code": hc})
    request(traveller, "POST", path, {"code": preview["code"]})
    pending = request(traveller, "GET", path)
    assert pending["count"] == 1 and not pending["towns"][0]["mutual"]
    # Replacing a device while keeping the same town preserves its shared list.
    traveller = "d2_" + secrets.token_hex(32)
    digest = hashlib.sha256(traveller.encode()).hexdigest().upper()
    sql(f"UPDATE devices SET access_hash='{digest}',generation=generation+1 WHERE player='{guest}'")
    assert request(traveller, "GET", path) == pending
    assert not request(traveller, "GET", "online/friends")["friends"]
    request(traveller, "POST", "online/visits", {"host": host}, 403)
    # A stale prompt cannot accept a replacement invitation.
    request(owner, "POST", answer + "/accept", expected=404)
    answer = inbox + "/" + request(owner, "GET", inbox)["towns"][0]["id"]
    request(owner, "POST", answer + "/accept")
    accepted = request(owner, "GET", path)
    assert accepted["requests"] == 0 and accepted["count"] == 1 and accepted["towns"][0]["mutual"]
    assert request(traveller, "POST", path, {"code": hc}, 409)["error"] == "already-friendly"
    request(owner, "POST", answer + "/decline", expected=404)
    assert request(traveller, "GET", path)["towns"][0]["open"]
    assert request(traveller, "GET", "online/friends")["friends"][0]["id"] == host
    request(owner, "PUT", "online/social/blocks/" + guest)
    blocked = request(traveller, "GET", path)["towns"][0]
    assert blocked["unavailable"] and not blocked["code"] and not blocked["open"]
    request(traveller, "POST", "online/visits", {"host": host}, 403)
    request(owner, "DELETE", "online/social/blocks/" + guest)
    request(owner, "DELETE", "online/gate")
    assert not request(traveller, "GET", path)["towns"][0]["open"]
    request(traveller, "POST", "online/visits", {"host": host}, 403)
    request(owner, "POST", "online/gate/open")
    visit = request(traveller, "POST", "online/visits", {"host": host})["id"]
    sql(f"UPDATE visits SET postcard_town='{h}' WHERE id='{visit}'")
    request(other, "POST", "visits/" + visit + "/heartbeat")
    request(owner, "DELETE", path + "/" + guest)
    assert request(owner, "GET", path)["count"] == request(traveller, "GET", path)["count"] == 0
    assert not request(traveller, "GET", inbox)["towns"]
    request(other, "POST", "visits/" + visit + "/heartbeat", expected=403)
    assert not request(owner, "GET", "online/gate")["guests"]
    request(traveller, "POST", "online/visits", {"host": host}, 403)

    # Fill 19 slots directly to exercise concurrent sends without exhausting
    # the public code lookup rate limit.
    codes = []
    for i in range(21):
        identity, player = secrets.token_hex(8).upper(), uuid.uuid4()
        code = "".join(secrets.choice("23456789ABCDEFGHJKLMNPQRSTUVWXYZ") for _ in range(8))
        codes.append(code)
        sql(f"""
            INSERT INTO players(id,name,salt,password,town_data,house_positions,shop_states,
                player_villager,player_villager2,player_villager3,player_villager4)
            SELECT '{player}','{secrets.token_hex(7)}',salt,password,town_data,house_positions,shop_states,
                player_villager,player_villager2,player_villager3,player_villager4 FROM players WHERE id='{host}';
            INSERT INTO initial_town_imports(player,town_identity,fingerprint,revision,save_commit,save_records)
            SELECT '{player}','{identity}','test',1,save_commit,save_records FROM initial_town_imports WHERE player='{host}';
            INSERT INTO town_visit_codes(town,code) VALUES('{identity}','{code}');
        """)
        if i < 19:
            sql(f"INSERT INTO friendly_towns(home,destination,slot) VALUES('{g}','{identity}',{i+1})")
        if i < 4:
            sql(f"INSERT INTO friendly_towns(home,destination,slot) VALUES('{identity}','{h}',1)")
    # Existing unreciprocated entries appear as paged requests.
    first = request(owner, "GET", inbox)
    second = request(owner, "GET", inbox + "?page=1")
    assert first["more"] and len(first["towns"]) == 3 and not second["more"]
    assert len(second["towns"]) == 1 and len({t["id"] for t in first["towns"] + second["towns"]}) == 4

    def add(code):
        return request(traveller, "POST", path, {"code": code}, (200, 409))

    with ThreadPoolExecutor(2) as pool:
        results = list(pool.map(add, codes[-2:]))
    assert sum("name" in r for r in results) == 1
    assert sum(r.get("error") == "friendly-towns-full" for r in results) == 1
    recent = request(traveller, "GET", path)
    assert recent["count"] == 20 and not recent["towns"][0]["mutual"]
    assert len(request(traveller, "GET", path+"?page=6")["towns"]) == 2

    # A recipient with a full list must be able to free a slot and retry acceptance.
    sql(f"INSERT INTO friendly_towns(home,destination,slot) VALUES('{h}','{g}',1)")
    accept = inbox + "/" + request(traveller, "GET", inbox)["towns"][0]["id"] + "/accept"
    assert request(traveller, "POST", accept, expected=409)["error"] == "friendly-towns-full"
    assert request(traveller, "GET", path)["requests"] == 1
    request(traveller, "DELETE", path + "/" + recent["towns"][0]["id"])
    assert request(traveller, "GET", path)["count"] == 19
    request(traveller, "POST", accept)
    recent = request(traveller, "GET", path)
    assert recent["count"] == 20 and recent["towns"][0]["code"] == hc and recent["towns"][0]["mutual"]
    # Retiring a town removes both directions and its code without deleting the account.
    sql(f"DELETE FROM initial_town_imports WHERE player='{guest}'")
    assert sql(f"SELECT count(*) FROM friendly_towns WHERE home='{g}' OR destination='{g}'") == "0"
    assert sql(f"SELECT count(*) FROM town_visit_codes WHERE town='{g}'") == "0"
    print("Short and legacy codes, friend requests, gates, revocation and concurrent capacity checks passed.")


if __name__ == "__main__":
    check()
