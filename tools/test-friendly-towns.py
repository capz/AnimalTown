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
    assert response.status == expected, (method, path, response.status, content[:120])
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
    host, h, owner, account = fixture()
    guest, g, traveller, other = fixture()
    hc = request(owner, "GET", path)["code"]
    gc = request(traveller, "GET", path)["code"]
    assert len(hc) == 8 and request(owner, "GET", path)["code"] == hc
    request(account, "GET", path, expected=401)
    request(owner, "POST", path, {"code": hc}, 404)
    request(owner, "POST", path, {"code": "invalid"}, 400)
    request(owner, "POST", "online/gate/open")
    request(account, "POST", "friends/" + guest)
    request(other, "POST", "friends/" + host)
    request(traveller, "POST", "online/visits", {"host": host}, 403)
    request(traveller, "POST", path, {"code": (hc[:4]+"-"+hc[4:]).lower()})
    pending = request(traveller, "GET", path)
    assert pending["count"] == 1 and not pending["towns"][0]["mutual"]
    # Replacing a device while keeping the same town preserves its shared list.
    traveller = "d2_" + secrets.token_hex(32)
    digest = hashlib.sha256(traveller.encode()).hexdigest().upper()
    sql(f"UPDATE devices SET access_hash='{digest}',generation=generation+1 WHERE player='{guest}'")
    assert request(traveller, "GET", path) == pending
    assert not request(traveller, "GET", "online/friends")["friends"]
    request(traveller, "POST", "online/visits", {"host": host}, 403)
    request(owner, "POST", path, {"code": gc})
    assert request(traveller, "GET", path)["towns"][0]["open"]
    assert request(traveller, "GET", "online/friends")["friends"][0]["id"] == host
    request(owner, "PUT", "online/social/blocks/" + guest)
    assert request(traveller, "GET", path)["towns"][0]["unavailable"]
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
    request(other, "POST", "visits/" + visit + "/heartbeat", expected=403)
    assert not request(owner, "GET", "online/gate")["guests"]
    request(traveller, "POST", "online/visits", {"host": host}, 403)

    # Fill 18 slots directly to exercise concurrent saves without exhausting
    # the public code lookup rate limit.
    codes = []
    for i in range(20):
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
            INSERT INTO town_visit_codes VALUES('{identity}','{code}');
        """)
        if i < 18:
            sql(f"INSERT INTO friendly_towns(home,destination,slot) VALUES('{g}','{identity}',{i+2})")
    def add(code):
        try:
            request(traveller, "POST", path, {"code": code})
            return True
        except AssertionError as error:
            if "friendly-towns-full" not in str(error):
                raise
            return False
    with ThreadPoolExecutor(2) as pool:
        assert sum(pool.map(add, codes[-2:])) == 1
    request(traveller, "POST", path, {"code": hc})
    recent = request(traveller, "GET", path)
    assert recent["count"] == 20 and recent["towns"][0]["code"] == hc
    assert len(request(traveller, "GET", path+"?page=6")["towns"]) == 2
    request(traveller, "DELETE", path + "/" + host)
    assert request(traveller, "GET", path)["count"] == 19
    # Retiring a town removes both directions and its code without deleting the account.
    sql(f"DELETE FROM initial_town_imports WHERE player='{guest}'")
    assert sql(f"SELECT count(*) FROM friendly_towns WHERE home='{g}' OR destination='{g}'") == "0"
    assert sql(f"SELECT count(*) FROM town_visit_codes WHERE code='{gc}'") == "0"
    print("Friendly town code, reciprocal permission, revocation, recency and concurrent capacity checks passed.")


if __name__ == "__main__":
    check()
