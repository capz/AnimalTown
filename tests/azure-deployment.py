#!/usr/bin/env python3
import copy
import datetime as dt
import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location('selector', Path(__file__).resolve().parents[1] / 'tools/azure/select-release.py')
selector = importlib.util.module_from_spec(spec)
spec.loader.exec_module(selector)


def run(number, commit='a' * 40, **updates):
    value = dict(run_number=number, head_sha=commit, conclusion='success', status='completed',
                 event='push', head_branch='main', repository={'full_name': 'capz/AnimalTown'},
                 html_url=f'https://github.com/capz/AnimalTown/actions/runs/{number}')
    value.update(updates)
    return value


def release(commit='a' * 40, version='0.135.0', **updates):
    tag = 'v' + version
    name = f'AnimalTown-server-{version}.zip'
    value = dict(tag_name=tag, target_commitish=commit, draft=False, prerelease=False,
                 assets=[dict(name=name, digest='sha256:' + 'b' * 64,
                              browser_download_url=f'https://github.com/capz/AnimalTown/releases/download/{tag}/{name}')])
    value.update(updates)
    return value


class WindowTests(unittest.TestCase):
    def test_amsterdam_boundaries_in_both_seasons(self):
        for date, start, end in [('2026-12-10', 20, 1), ('2026-06-10', 19, 0)]:
            with self.subTest(date=date):
                day = dt.datetime.fromisoformat(date).replace(tzinfo=dt.timezone.utc)
                self.assertFalse(selector.window_open(day.replace(hour=start - 1, minute=59)))
                self.assertTrue(selector.window_open(day.replace(hour=start)))
                next_day = day + dt.timedelta(days=1)
                self.assertTrue(selector.window_open(next_day.replace(hour=end) - dt.timedelta(minutes=1)))
                self.assertFalse(selector.window_open(next_day.replace(hour=end)))

    def test_daylight_saving_transition(self):
        # Spring skips 02:00; autumn's repeated 02:00 is outside this window.
        for stamp, expected in [('2026-03-29T00:59:00+00:00', True),
                                ('2026-03-29T01:00:00+00:00', False),
                                ('2026-10-25T00:00:00+00:00', False),
                                ('2026-10-25T01:00:00+00:00', False)]:
            self.assertEqual(selector.window_open(dt.datetime.fromisoformat(stamp)), expected)


class SelectionTests(unittest.TestCase):
    def test_newest_passing_main_build_wins_regardless_of_release_or_rerun_order(self):
        selected = selector.select_release([run(5), run(8, 'c' * 40), run(7, 'd' * 40)],
                                           [release('d' * 40), release(), release('c' * 40)])
        self.assertEqual(selected['commit'], 'c' * 40)
        self.assertEqual(selected['digest'], 'b' * 64)

    def test_rejects_non_main_unsuccessful_or_foreign_runs(self):
        for updates in [dict(conclusion='failure'), dict(status='in_progress'), dict(event='pull_request'),
                        dict(head_branch='feature'), dict(repository={'full_name': 'other/AnimalTown'})]:
            with self.subTest(updates=updates):
                self.assertIsNone(selector.select_release([run(1, **updates)], [release()]))

    def test_rejects_drafts_previews_and_mismatched_identity(self):
        for updates in [dict(draft=True), dict(prerelease=True), dict(tag_name='v0.135.0+abcdef'),
                        dict(target_commitish='main'), dict(target_commitish='c' * 40)]:
            with self.subTest(updates=updates):
                self.assertIsNone(selector.select_release([run(1)], [release(**updates)]))

    def test_missing_ambiguous_or_unverified_asset_is_never_deployed(self):
        good = release()
        bad_assets = [[], good['assets'] * 2]
        for key, value in [('digest', None), ('digest', 'sha256:abc'),
                           ('browser_download_url', 'https://other.example/bundle.zip')]:
            asset = copy.deepcopy(good['assets'][0])
            asset[key] = value
            bad_assets.append([asset])
        for assets in bad_assets:
            with self.subTest(assets=assets):
                self.assertIsNone(selector.select_release([run(1)], [release(assets=assets)]))

    def test_waits_for_published_release_of_successful_build(self):
        selected = selector.select_release([run(2, 'c' * 40), run(1)], [release()])
        self.assertEqual(selected['commit'], 'a' * 40)

    def test_manual_main_release_build_is_also_eligible(self):
        self.assertIsNotNone(selector.select_release([run(1, event='workflow_dispatch')], [release()]))


if __name__ == '__main__':
    unittest.main()
