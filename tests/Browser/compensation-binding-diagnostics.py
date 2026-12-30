"""Execute the original designer IIFE with HTTP/shell fixtures; this is not full-app/provider QA."""
import argparse, json
from pathlib import Path
from playwright.sync_api import sync_playwright
parser = argparse.ArgumentParser()
parser.add_argument('--script', type=Path, required=True)
parser.add_argument('--output', type=Path, required=True)
parser.add_argument('--executable')
args = parser.parse_args()
html = '<!doctype html><html><body><main data-orchestration-designer data-can-edit="true" data-orchestration-id="fixture-orchestration" data-version-id="fixture-version" data-compensation-element-url="/element" data-save-compensation-task-url="/save"><section data-roadmap-view-panel="compensation"><div data-orchestration-roadmap></div></section></main><aside data-element-editor-drawer hidden><span data-element-editor-kind></span><h2 data-element-editor-title></h2><div data-element-editor-actions></div><span data-element-editor-status></span><div data-element-editor-body></div></aside><div data-element-editor-backdrop hidden></div></body></html>'
payload = {'id': 'task-fixture', 'stageId': 'stage-fixture', 'key': 'UndoTask', 'name': 'Undo task', 'topic': 'Orders-QA / Undo_v1', 'messagingVersion': '1.0.0', 'taskKind': 'Messaging', 'hasMessagingSchemaValidation': True, 'messagingSchemaContractKey': 'Orders.Undo_v1', 'messagingSchemaContractVersion': '1.0.0', 'parallelGroups': [], 'relations': [], 'forwardElements': []}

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
        for scenario in ['field-errors', 'saved-warnings', 'created-task-repeat', 'generic-error', 'errors-retry-warnings', 'unmapped-warning']:
            page = browser.new_page(viewport={'width': width, 'height': height})
            page.set_default_timeout(2500)
            errors = []
            page.on('pageerror', lambda e: errors.append(str(e)))
            requests = []
            initial = {**payload, 'id': '' if scenario == 'created-task-repeat' else payload['id']}

            def route(r):
                if '/element?' in r.request.url:
                    r.fulfill(status=200, content_type='application/json', body=json.dumps(initial))
                    return
                if r.request.url.endswith('/save'):
                    requests.append(r.request.post_data_json)
                    if scenario == 'field-errors' or (scenario == 'errors-retry-warnings' and len(requests) == 1):
                        response = {'message': 'Correct the highlighted bindings.', 'fieldErrors': [diagnostic('Topic', 'Remove control characters.', 'BindingControlCharacter'), diagnostic('MessagingSchemaContractKey', '<img src=x onerror=alert(1)> Select an existing command.', 'BindingNotFound', True)]}
                        r.fulfill(status=400, content_type='application/json', body=json.dumps(response))
                        return
                    if scenario == 'generic-error':
                        r.fulfill(status=500, content_type='text/html', body='<html><body>Internal failure</body></html>')
                        return
                    warnings = [diagnostic('Topic', 'The broker lookup is unavailable. Verify before activation.', 'BindingLookupUnavailable'), diagnostic('MessagingSchemaContractKey', 'Contract existence is unverified. Confirm before activation.', pascal=True)]
                    if scenario == 'unmapped-warning':
                        warnings = [diagnostic('FutureField[0]', 'Verify this external reference before activation.')]
                    if scenario == 'errors-retry-warnings' and len(requests) == 3:
                        warnings = []
                    r.fulfill(status=200, content_type='application/json', body=json.dumps({'success': True, 'id': 'persisted-task-fixture', 'warnings': warnings}))
                    return
                r.fulfill(status=200, content_type='text/html', body=html)
            page.route('**/*', route)
            try:
                page.goto('http://127.0.0.1:3000/probe')
                page.add_script_tag(path=str(args.script))
                page.locator('[data-orchestration-roadmap]').evaluate("root=>root.dispatchEvent(new CustomEvent('roadmap:edit-node',{detail:{node:{Id:'task-task-fixture',Kind:'task',ParentNodeId:'stage-stage-fixture',Data:{}}}}))")
                drawer = page.locator('[data-element-editor-drawer]')
                drawer.wait_for(state='visible')
                save = drawer.get_by_role('button', name='Create task' if scenario == 'created-task-repeat' else 'Save task', exact=True)
                save.click()
                page.wait_for_function('() => !document.querySelector(".od-element-editor-footer button").disabled || document.querySelector("[data-element-editor-drawer]").hidden')
                assert len(requests) == 1
                assert requests[0]['topic'] == payload['topic']
                assert requests[0]['messagingSchemaContractKey'] == payload['messagingSchemaContractKey']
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
                    assert drawer.get_by_role('button', name='Save task', exact=True).is_enabled()
                    if scenario == 'created-task-repeat':
                        drawer.get_by_role('button', name='Save task', exact=True).click()
                        page.wait_for_function('() => !document.querySelector(".od-element-editor-footer button").disabled')
                        assert len(requests) == 2
                        assert requests[0]['taskId'] == ''
                        assert requests[1]['taskId'] == 'persisted-task-fixture'
                        assert linked(page, 'warning').count() == 2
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
