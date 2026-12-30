"""Exercise the original task form and multipart requests with fixture HTTP; not full application QA."""
import argparse
import json
from email import policy
from email.parser import BytesParser
from pathlib import Path
from playwright.sync_api import sync_playwright

parser = argparse.ArgumentParser()
parser.add_argument('--script', type=Path, required=True)
parser.add_argument('--output', type=Path, required=True)
parser.add_argument('--executable')
args = parser.parse_args()
html = '''<!doctype html><html><body>
<main data-orchestration-designer data-can-edit="true" data-orchestration-id="fixture-orchestration" data-version-id="fixture-version" data-stage-page-template="/stages/__stageId__">
<section data-roadmap-view-panel="forward"><div data-orchestration-roadmap></div></section></main>
<aside data-element-editor-drawer hidden><span data-element-editor-kind></span><h2 data-element-editor-title></h2><div data-element-editor-actions></div><span data-element-editor-status></span><div data-element-editor-body></div></aside><div data-element-editor-backdrop hidden></div>
</body></html>'''
payload = {'taskId': 'task-fixture', 'key': 'Send', 'name': 'Send task', 'kind': 'Messaging',
           'messagingTopic': 'Orders-QA / Created_v1', 'messagingVersion': '1.0.0',
           'hasMessagingSchemaValidation': True, 'messagingSchemaContractKey': 'Orders.Created_v1',
           'messagingSchemaContractVersion': '1.0.0'}


def diagnostic(path, message, code='BindingUnverified'):
    return {'fieldPath': path, 'message': message, 'code': code}


def multipart(request):
    content_type = request.headers['content-type']
    raw = b'Content-Type: ' + content_type.encode() + b'\r\nMIME-Version: 1.0\r\n\r\n' + request.post_data_buffer
    message = BytesParser(policy=policy.default).parsebytes(raw)
    return {part.get_param('name', header='content-disposition'): part.get_content() for part in message.iter_parts()}


def linked(page, kind):
    rows = page.locator('[data-binding-diagnostic="' + kind + '"]')
    identities = rows.evaluate_all('xs => xs.map(x => x.id)')
    assert len(identities) == len(set(identities))
    for identity in identities:
        assert page.locator('[aria-describedby~="' + identity + '"]').count() == 1
        assert page.locator('#' + identity).is_visible()
    return rows


results = []
with sync_playwright() as playwright:
    browser = playwright.chromium.launch(headless=True, **({'executable_path': args.executable} if args.executable else {}))
    for width, height in [(1440, 1000), (390, 844)]:
        for scenario in ['field-errors', 'saved-warnings', 'created-task-repeat', 'generic-error',
                         'errors-retry-warnings', 'unmapped-warning', 'unconfirmed-html', 'missing-identity']:
            page = browser.new_page(viewport={'width': width, 'height': height})
            page.set_default_timeout(2500)
            errors = []
            page.on('pageerror', lambda error: errors.append(str(error)))
            requests = []
            initial = {**payload, 'taskId': '' if scenario in ['created-task-repeat', 'missing-identity'] else payload['taskId']}

            def route(r):
                if 'handler=ParallelGroups' in r.request.url:
                    r.fulfill(status=200, content_type='application/json', body='[]')
                    return
                if 'handler=TaskForEdit' in r.request.url:
                    r.fulfill(status=200, content_type='application/json', body=json.dumps(initial))
                    return
                if 'handler=CreateTask' in r.request.url:
                    requests.append(multipart(r.request))
                    if scenario == 'field-errors' or (scenario == 'errors-retry-warnings' and len(requests) == 1):
                        response = {'message': 'Review the highlighted task fields.', 'fieldErrors': [
                            diagnostic('NewTask.MessagingTopic', 'Remove control characters.', 'BindingControlCharacter'),
                            diagnostic('NewTask.MessagingSchemaContractKey', '<img src=x onerror=alert(1)> Select a contract.', 'BindingNotFound')]}
                        r.fulfill(status=400, content_type='application/json', body=json.dumps(response))
                        return
                    if scenario in ['generic-error', 'unconfirmed-html']:
                        r.fulfill(status=500 if scenario == 'generic-error' else 200,
                                  content_type='text/html', body='<html><body>Validation page</body></html>')
                        return
                    warnings = [diagnostic('NewTask.MessagingTopic', 'Broker existence is unverified. Confirm before activation.'),
                                diagnostic('NewTask.MessagingSchemaContractKey', 'Contract lookup is unavailable. Verify before activation.', 'BindingLookupUnavailable')]
                    if scenario == 'unmapped-warning':
                        warnings = [diagnostic('NewTask.FutureField', 'Verify this external reference before activation.')]
                    if scenario == 'errors-retry-warnings' and len(requests) == 3:
                        warnings = []
                    response = {'success': True, 'warnings': warnings}
                    if scenario != 'missing-identity':
                        response['id'] = requests[-1]['NewTask.TaskId'] or 'persisted-task-fixture'
                    r.fulfill(status=200, content_type='application/json', body=json.dumps(response))
                    return
                r.fulfill(status=200, content_type='text/html', body=html)

            page.route('**/*', route)
            try:
                page.goto('http://127.0.0.1:3000/probe')
                page.add_script_tag(path=str(args.script))
                page.locator('[data-orchestration-roadmap]').evaluate("root => root.dispatchEvent(new CustomEvent('roadmap:edit-node', {detail:{node:{Id:'task-task-fixture',Kind:'task',ParentNodeId:'stage-stage-fixture',Data:{}}}}))")
                drawer = page.locator('[data-element-editor-drawer]')
                drawer.wait_for(state='visible')
                save = drawer.get_by_role('button', name='Save task', exact=True)
                save.click()
                page.wait_for_function('() => document.querySelector("[data-element-editor-drawer]").hidden || document.querySelector(".od-element-editor-footer .od-item-meta")?.textContent !== "Saving…"')
                assert len(requests) == 1
                assert requests[0]['NewTask.MessagingTopic'] == payload['messagingTopic']
                assert requests[0]['NewTask.MessagingSchemaContractKey'] == payload['messagingSchemaContractKey']
                if scenario in ['field-errors', 'errors-retry-warnings']:
                    assert drawer.is_visible()
                    assert linked(page, 'error').count() == 2
                    assert drawer.locator('[aria-invalid="true"]').count() == 2
                    assert drawer.locator('img').count() == 0
                    assert save.is_enabled()
                    if scenario == 'errors-retry-warnings':
                        old_ids = linked(page, 'error').evaluate_all('xs => xs.map(x => x.id)')
                        save.click()
                        page.wait_for_function('() => !document.querySelector(".od-element-editor-footer button").disabled')
                        assert linked(page, 'warning').count() == 2
                        assert drawer.locator('[aria-invalid="true"]').count() == 0
                        descriptions = drawer.locator('[aria-describedby]').evaluate_all('xs => xs.map(x=>x.getAttribute("aria-describedby")).join(" ")')
                        assert not any(identity in descriptions for identity in old_ids)
                        save.click()
                        page.wait_for_function('() => document.querySelector("[data-element-editor-drawer]").hidden')
                        assert len(requests) == 3
                elif scenario == 'generic-error':
                    assert drawer.is_visible()
                    assert save.is_enabled()
                    assert page.locator('[data-binding-diagnostic]').count() == 0
                elif scenario in ['unconfirmed-html', 'missing-identity']:
                    assert drawer.is_visible()
                    assert save.is_disabled()
                    assert 'could not be confirmed' in drawer.inner_text()
                    drawer.locator('form').evaluate("form => form.dispatchEvent(new Event('submit', {bubbles:true,cancelable:true}))")
                    page.evaluate('() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))')
                    assert len(requests) == 1
                elif scenario == 'unmapped-warning':
                    assert drawer.is_visible()
                    assert page.locator('[data-binding-diagnostic="warning"]').count() == 1
                    assert 'NewTask.FutureField' in drawer.inner_text()
                else:
                    assert drawer.is_visible()
                    assert linked(page, 'warning').count() == 2
                    assert 'before activation' in drawer.locator('[data-element-editor-status]').inner_text()
                    assert save.is_enabled()
                    if scenario == 'created-task-repeat':
                        save.click()
                        page.wait_for_function('() => !document.querySelector(".od-element-editor-footer button").disabled')
                        assert len(requests) == 2
                        assert requests[0]['NewTask.TaskId'] == ''
                        assert requests[1]['NewTask.TaskId'] == 'persisted-task-fixture'
                        assert requests[1]['taskId'] == 'persisted-task-fixture'
                        assert linked(page, 'warning').count() == 2
                assert not errors, errors
                results.append({'viewport': [width, height], 'scenario': scenario, 'passed': True, 'requestCount': len(requests)})
            except Exception as error:
                results.append({'viewport': [width, height], 'scenario': scenario, 'passed': False,
                                'error': str(error), 'pageErrors': errors})
            finally:
                page.close()
    browser.close()
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text(json.dumps({'scope': __doc__, 'cases': results, 'passed': all(x['passed'] for x in results)}, indent=2) + '\n')
print(json.dumps({'cases': len(results), 'passed': sum(x['passed'] for x in results), 'failed': sum(not x['passed'] for x in results)}))
raise SystemExit(0 if all(x['passed'] for x in results) else 1)
