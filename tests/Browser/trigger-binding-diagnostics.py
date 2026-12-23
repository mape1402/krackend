"""Execute the original designer IIFE with HTTP/shell fixtures; this is not full-app/provider QA."""
import argparse, json
from pathlib import Path
from playwright.sync_api import sync_playwright
parser = argparse.ArgumentParser()
parser.add_argument('--script', type=Path, required=True)
parser.add_argument('--output', type=Path, required=True)
parser.add_argument('--executable')
args = parser.parse_args()
html = '<!doctype html><html><body><main data-orchestration-designer data-can-edit="true" data-orchestration-id="fixture-orchestration" data-version-id="fixture-version" data-save-trigger-url="/save"><section data-roadmap-view-panel="forward"><div data-orchestration-roadmap></div></section></main><button data-roadmap-undo>Undo</button><button data-roadmap-redo>Redo</button><aside data-element-editor-drawer hidden><span data-element-editor-kind></span><h2 data-element-editor-title></h2><div data-element-editor-actions></div><span data-element-editor-status></span><div data-element-editor-body></div></aside><div data-element-editor-backdrop hidden></div></body></html>'
payload = {'triggerId': 'trigger-fixture', 'key': 'Created', 'eventTopic': 'Orders-QA / Created_v1', 'eventVersion': '1.0.0', 'triggerType': 'Event', 'hasEventSchemaValidation': True, 'eventSchemaContractKey': 'Orders.Created_v1', 'eventSchemaContractVersion': '1.0.0'}

def diagnostic(path, message, code='BindingUnverified', pascal=False):
    return {'FieldPath' if pascal else 'fieldPath': path, 'Message' if pascal else 'message': message, 'Code' if pascal else 'code': code}

def linked(page, kind):
    rows = page.locator('[data-binding-diagnostic="' + kind + '"]')
    identities = rows.evaluate_all('xs=>xs.map(x=>x.id)')
    assert len(identities) == len(set(identities))
    for identity in identities:
        control = page.locator('[aria-describedby~="' + identity + '"]')
        assert control.count() == 1
        assert page.locator('#' + identity).is_visible()
    return rows
results = []
with sync_playwright() as playwright:
    browser = playwright.chromium.launch(headless=True, **{'executable_path': args.executable} if args.executable else {})
    for width, height in [(1440, 1000), (390, 844)]:
        for scenario in ['field-errors', 'saved-warnings', 'created-trigger-repeat', 'generic-error', 'errors-retry-warnings', 'unmapped-warning', 'history-snapshots', 'rejected-400-history', 'rejected-500-history']:
            page = browser.new_page(viewport={'width': width, 'height': height})
            page.set_default_timeout(2500)
            errors = []
            page.on('pageerror', lambda e: errors.append(str(e)))
            requests = []
            initial = {**payload, 'triggerId': '' if scenario == 'created-trigger-repeat' else payload['triggerId']}

            def route(r):
                if 'handler=TriggerForEdit' in r.request.url:
                    r.fulfill(status=200, content_type='application/json', body=json.dumps(initial))
                    return
                if '/save?' in r.request.url:
                    requests.append(r.request.post_data_json)
                    if scenario == 'field-errors' or (scenario in ['errors-retry-warnings', 'rejected-400-history'] and len(requests) == 1):
                        response = {'message': 'Correct the highlighted bindings.', 'fieldErrors': [diagnostic('EventTopic', 'Remove control characters.', 'BindingControlCharacter'), diagnostic('EventSchemaContractKey', '<img src=x onerror=alert(1)> Select an existing command.', 'BindingNotFound', True)]}
                        r.fulfill(status=400, content_type='application/json', body=json.dumps(response))
                        return
                    if scenario == 'generic-error' or (scenario == 'rejected-500-history' and len(requests) == 1):
                        r.fulfill(status=500, content_type='text/html', body='<html><body>Internal failure</body></html>')
                        return
                    warnings = [diagnostic('EventTopic', 'The broker lookup is unavailable. Verify before activation.', 'BindingLookupUnavailable'), diagnostic('EventSchemaContractKey', 'Contract existence is unverified. Confirm before activation.', pascal=True)]
                    if scenario == 'unmapped-warning':
                        warnings = [diagnostic('FutureField[0]', 'Verify this external reference before activation.')]
                    if scenario == 'errors-retry-warnings' and len(requests) == 3:
                        warnings = []
                    r.fulfill(status=200, content_type='application/json', body=json.dumps({'success': True, 'id': requests[-1].get('TriggerId') or 'persisted-trigger-fixture', 'warnings': warnings}))
                    return
                r.fulfill(status=200, content_type='text/html', body=html)
            page.route('**/*', route)
            try:
                page.goto('http://127.0.0.1:3000/probe')
                page.add_script_tag(path=str(args.script))
                page.locator('[data-orchestration-roadmap]').evaluate("root=>root.dispatchEvent(new CustomEvent('roadmap:edit-node',{detail:{node:{Id:'trigger-trigger-fixture',Kind:'trigger',Data:{}}}}))")
                drawer = page.locator('[data-element-editor-drawer]')
                drawer.wait_for(state='visible')
                save = drawer.get_by_role('button', name='Create trigger' if scenario == 'created-trigger-repeat' else 'Save trigger', exact=True)
                if scenario.startswith('rejected-'):
                    rejected_topic = 'Orders.\x01Rejected' if scenario == 'rejected-400-history' else 'Orders.Rejected'
                    drawer.get_by_label('Topic', exact=False).fill(rejected_topic)
                    drawer.get_by_label('Description', exact=True).fill('Rejected draft')
                    drawer.get_by_label('Contract key', exact=False).fill('Rejected.Contract')
                    save.click()
                    page.wait_for_function('() => !document.querySelector(".od-element-editor-footer button").disabled')
                    assert len(requests) == 1
                    assert requests[0]['EventTopic'] == rejected_topic
                    assert requests[0]['Description'] == 'Rejected draft'
                    assert drawer.is_visible() and save.is_enabled()
                    assert page.locator('[data-roadmap-undo]').is_disabled(), 'Rejected saves must not create history.'
                    drawer.get_by_label('Topic', exact=False).fill('Orders.Corrected')
                    drawer.get_by_label('Description', exact=True).fill('Corrected draft')
                    drawer.get_by_label('Contract key', exact=False).fill('Corrected.Contract')
                    save.click()
                    page.wait_for_function('() => !document.querySelector(".od-element-editor-footer button").disabled')
                    assert len(requests) == 2 and requests[1]['EventTopic'] == 'Orders.Corrected'
                    assert linked(page, 'warning').count() == 2
                    assert page.locator('[data-binding-diagnostic="error"]').count() == 0
                    page.keyboard.press('Control+z')
                    page.wait_for_function('() => document.querySelector("[data-element-editor-drawer]").hidden')
                    assert len(requests) == 3
                    assert requests[2]['EventTopic'] == payload['eventTopic'], f'Undo posted failed draft: {requests[2]["EventTopic"]!r}'
                    assert requests[2]['Description'] == ''
                    assert requests[2]['EventSchemaContractKey'] == payload['eventSchemaContractKey']
                    assert requests[2]['TriggerId'] == payload['triggerId']
                    page.keyboard.press('Control+y')
                    page.wait_for_function('() => !document.querySelector("[data-roadmap-undo]").disabled')
                    assert len(requests) == 4
                    assert requests[3] == requests[1], 'Redo must restore the confirmed corrected snapshot.'
                    assert not errors, errors
                    results.append({'viewport': [width, height], 'scenario': scenario, 'passed': True, 'requestCount': len(requests)})
                    continue
                if scenario == 'history-snapshots':
                    drawer.get_by_label('Topic', exact=False).fill('Orders.First')
                save.click()
                page.wait_for_function('() => document.querySelector("[data-element-editor-drawer]").hidden || !document.querySelector(".od-element-editor-footer button")?.disabled')
                assert len(requests) == 1
                assert requests[0]['EventTopic'] == ('Orders.First' if scenario == 'history-snapshots' else payload['eventTopic'])
                assert requests[0]['EventSchemaContractKey'] == payload['eventSchemaContractKey']
                if scenario in ['field-errors', 'errors-retry-warnings']:
                    assert linked(page, 'error').count() == 2
                    assert drawer.locator('[aria-invalid="true"]').count() == 2
                    assert drawer.locator('img').count() == 0
                    assert drawer.is_visible()
                    assert save.is_enabled()
                    assert '<img src=x onerror=alert(1)>' in linked(page, 'error').all_inner_texts()[1]
                    if scenario == 'errors-retry-warnings':
                        old_ids = linked(page, 'error').evaluate_all('xs=>xs.map(x=>x.id)')
                        save.click()
                        page.wait_for_function('() => !document.querySelector(".od-element-editor-footer button").disabled')
                        assert linked(page, 'warning').count() == 2
                        assert page.locator('[data-binding-diagnostic="error"]').count() == 0
                        assert drawer.locator('[aria-invalid="true"]').count() == 0
                        descriptions = drawer.locator('[aria-describedby]').evaluate_all('xs=>xs.map(x=>x.getAttribute("aria-describedby")).join(" " )')
                        assert not any((identity in descriptions for identity in old_ids))
                        save.click()
                        page.wait_for_function('() => document.querySelector("[data-element-editor-drawer]").hidden')
                        assert len(requests) == 3
                elif scenario == 'generic-error':
                    assert drawer.is_visible()
                    assert 'The change could not be saved (500).' in drawer.inner_text()
                    assert page.locator('[data-binding-diagnostic]').count() == 0
                    assert save.is_enabled()
                elif scenario == 'unmapped-warning':
                    assert drawer.is_visible()
                    assert page.locator('[data-binding-diagnostic="warning"]').count() == 1
                    assert 'FutureField[0]' in drawer.inner_text()
                    assert drawer.locator('[aria-invalid="true"]').count() == 0
                    assert save.is_enabled()
                else:
                    assert drawer.is_visible()
                    assert linked(page, 'warning').count() == 2
                    assert drawer.locator('[aria-invalid="true"]').count() == 0
                    assert 'before activation' in drawer.locator('[data-element-editor-status]').inner_text()
                    assert drawer.get_by_role('button', name='Save trigger', exact=True).is_enabled()
                    if scenario == 'created-trigger-repeat':
                        drawer.get_by_role('button', name='Save trigger', exact=True).click()
                        page.wait_for_function('() => !document.querySelector(".od-element-editor-footer button").disabled')
                        assert len(requests) == 2
                        assert requests[0]['TriggerId'] == ''
                        assert requests[1]['TriggerId'] == 'persisted-trigger-fixture'
                        assert linked(page, 'warning').count() == 2
                    if scenario == 'history-snapshots':
                        drawer.get_by_label('Topic', exact=False).fill('Orders.Second')
                        drawer.get_by_role('button', name='Save trigger', exact=True).click()
                        page.wait_for_function('() => !document.querySelector(".od-element-editor-footer button").disabled')
                        page.keyboard.press('Control+z')
                        page.wait_for_function('() => document.querySelector("[data-element-editor-drawer]").hidden')
                        assert len(requests) == 3
                        assert requests[2]['EventTopic'] == 'Orders.First'
                        assert requests[2]['TriggerId'] == payload['triggerId']
                        page.keyboard.press('Control+y')
                        page.wait_for_function('() => !document.querySelector("[data-roadmap-undo]").disabled')
                        assert len(requests) == 4
                        assert requests[3]['EventTopic'] == 'Orders.Second'
                assert not errors, errors
                results.append({'viewport': [width, height], 'scenario': scenario, 'passed': True, 'requestCount': len(requests)})
            except Exception as error:
                results.append({'viewport': [width, height], 'scenario': scenario, 'passed': False, 'error': str(error), 'pageErrors': errors, 'footer': page.locator('.od-element-editor-footer').all_inner_texts()})
            finally:
                page.close()
    browser.close()
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text(json.dumps({'scope': __doc__, 'cases': results, 'passed': all((x['passed'] for x in results))}, indent=2) + '\n')
print(json.dumps({'cases': len(results), 'passed': sum((x['passed'] for x in results)), 'failed': sum((not x['passed'] for x in results))}))
raise SystemExit(0 if all((x['passed'] for x in results)) else 1)
