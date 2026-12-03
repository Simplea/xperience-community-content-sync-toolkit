import { useState } from "react";

import { ActionComponentProps, usePageCommand } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  NotificationBarWarning,
  SidePanel,
  SidePanelSize,
  TreeNode,
  TreeNodeTitle,
  TreeView,
} from "@kentico/xperience-admin-components";

/** One row of the plan (DeleteOnTargetDialogRow). */
interface PlanRow {
  readonly rowId: string;
  readonly name: string;
  readonly state: "goes" | "withParent" | "refused";
  readonly reason: string | null;
  readonly notes: string[];
  readonly childPages: string[];
}

/** What the page answers before anything is deleted (DeleteOnTargetDialogPlan). */
interface Plan {
  readonly rows: PlanRow[];
  readonly count: number;
  readonly failure: string | null;
}

/** What the page answers after deleting (DeleteOnTargetDialogResult). */
interface Result {
  readonly succeeded: boolean;
  readonly message: string;
  readonly rows: PlanRow[];
}

interface DeleteOnTargetProps extends ActionComponentProps<{ readonly selectedIdentifiers: string | string[] }> {
  readonly targetName: string;
}

const styles = `
.cstk-dp { font-size: 14px; line-height: 1.45; color: var(--color-text-default, #151515); }
.cstk-dp p { margin: 0 0 16px; }
.cstk-dp h4 { margin: 20px 0 8px; font-size: 14px; font-weight: 600; }
.cstk-dp .cstk-node { display: flex; flex-direction: column; padding: 2px 0; min-width: 0; }
.cstk-dp .cstk-node-head { display: flex; align-items: center; gap: 8px; }
.cstk-dp .cstk-badge { font-size: 12px; font-weight: 600; border-radius: 10px; padding: 1px 8px; white-space: nowrap; }
.cstk-dp .cstk-child { background: #eeeaec; color: #6b6470; }
.cstk-dp .cstk-done { background: #e3f4f1; color: #0b7a6c; }
.cstk-dp .cstk-note { font-size: 13px; color: var(--color-text-low-emphasis, #6b6470); }
.cstk-dp .cstk-reason { font-size: 13px; color: var(--color-alert-text, #c4001a); }
.cstk-dp .cstk-items { border-top: 1px solid #e7e1e4; }
.cstk-dp .cstk-item { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: 4px 12px; padding: 10px 4px; border-bottom: 1px solid #e7e1e4; }
.cstk-dp .cstk-item .cstk-note, .cstk-dp .cstk-item .cstk-reason { grid-column: 1 / -1; }
.cstk-dp .cstk-page { padding: 10px 4px; border-bottom: 1px solid #e7e1e4; }
.cstk-dp .cstk-path { font-weight: 600; word-break: break-all; }
.cstk-dp .cstk-children { margin-top: 6px; }
.cstk-dp .cstk-failure { color: var(--color-alert-text, #c4001a); }
.cstk-dp-footer { display: flex; justify-content: flex-end; gap: 16px; }
`;

const identifiersOf = (selected: string | string[] | undefined) =>
  selected === undefined ? [] : Array.isArray(selected) ? [...selected] : [selected];

const isPage = (row: PlanRow) => row.name.startsWith("/");

/** A child page path's place under its parent: the paths of every level between them. */
interface PageNode {
  readonly path: string;
  readonly children: PageNode[];
}

// The child pages that go with a page, as a tree under it, from their paths.
const childTree = (parent: string, paths: string[]): PageNode[] => {
  const direct = paths.filter((path) => path.startsWith(parent + "/") && !path.slice(parent.length + 1).includes("/"));
  return direct.map((path) => ({ path, children: childTree(path, paths) }));
};

const leaf = (path: string) => path.slice(path.lastIndexOf("/") + 1) || path;

const Badge = ({ kind, label }: { kind: "child" | "done"; label: string }) =>
  <span className={`cstk-badge cstk-${kind}`}>{label}</span>;

/**
 * Delete on target, in a side panel worded like Kentico's own Move to recycle bin dialog: pages with the child
 * pages moved with them as a tree, content items as a list, what isn't moved and why, then the result.
 * Nothing is moved before the editor confirms; everything goes to the target's recycle bin. See docs/specs/delete-on-target.md.
 */
export const DeleteOnTargetPanelComponent = (props: DeleteOnTargetProps) => {
  const identifiers = identifiersOf(props.componentData?.selectedIdentifiers);
  const [plan, setPlan] = useState<Plan | null>(null);
  const [result, setResult] = useState<Result | null>(null);
  const [deleting, setDeleting] = useState(false);

  usePageCommand<Plan, { identifiers: string[] }>("PlanDeleteOnTarget", {
    data: { identifiers },
    executeOnMount: true,
    after: (answer) => setPlan(answer ?? { rows: [], count: 0, failure: "The page didn't answer. Try again." }),
  });

  const { execute: runDelete } = usePageCommand<Result, { identifiers: string[] }>("DeleteOnTarget", {
    data: { identifiers },
    after: (answer) => {
      setDeleting(false);
      setResult(answer ?? { succeeded: false, message: "The page didn't answer. Refresh the list to see what was moved to the recycle bin.", rows: [] });
    },
  });

  const close = () => {
    if (result) {
      props.onActionExecuted();
    }

    props.unloadComponent();
  };

  const rows = result?.rows ?? plan?.rows ?? [];
  const going = rows.filter((row) => row.state === "goes");
  const refused = rows.filter((row) => row.state === "refused");
  const count = plan?.count ?? 0;

  const pageNode = (node: PageNode, level: number, label: string): JSX.Element => (
    <TreeNode
      key={node.path}
      isDraggable={false}
      level={level}
      nodeIdentifier={node.path}
      isExpanded
      isToggleable={false}
      omitExpandButton
      renderNode={() => (
        <div className="cstk-node">
          <div className="cstk-node-head">
            <TreeNodeTitle>{leaf(node.path)}</TreeNodeTitle>
            <Badge kind={result ? "done" : "child"} label={label} />
          </div>
        </div>
      )}
    >
      {node.children.map((child) => pageNode(child, level + 1, label))}
    </TreeNode>
  );

  // A page: its path and status, what happens with it, then the child pages that go with it as a tree.
  // Kentico's tree rows are one line high, so the notes stay outside the tree.
  const pageBlock = (row: PlanRow): JSX.Element => {
    const children = childTree(row.name, row.childPages);
    return (
      <div key={row.rowId} className="cstk-page">
        <div className="cstk-node-head">
          <span className="cstk-path">{row.name}</span>
          {result && <Badge kind="done" label="Moved" />}
        </div>
        {row.notes.map((note) => <div key={note} className="cstk-note">{note}</div>)}
        {children.length > 0 && (
          <div className="cstk-children">
            <div className="cstk-note">{`With ${row.childPages.length} child page${row.childPages.length === 1 ? "" : "s"}:`}</div>
            <TreeView>{children.map((child) => pageNode(child, 0, result ? "Moved with its parent" : "Child page"))}</TreeView>
          </div>
        )}
      </div>
    );
  };

  const item = (row: PlanRow, kept: boolean) => (
    <div key={row.rowId} className="cstk-item">
      <span>{row.name}</span>
      {!kept && result ? <Badge kind="done" label="Moved" /> : <span />}
      {row.reason && <span className="cstk-reason">{row.reason}</span>}
      {!kept && row.notes.map((note) => <span key={note} className="cstk-note">{note}</span>)}
    </div>
  );

  let body;
  if (!plan) {
    body = <p>Checking with {props.targetName}…</p>;
  } else if (plan.failure) {
    body = <p className="cstk-failure">{plan.failure}</p>;
  } else {
    const pages = going.filter(isPage);
    const items = going.filter((row) => !isPage(row));
    body = (
      <>
        {result && <p className={result.succeeded ? undefined : "cstk-failure"}>{result.message}</p>}
        {pages.length > 0 && (
          <>
            <h4>Pages</h4>
            <div className="cstk-items">{pages.map(pageBlock)}</div>
          </>
        )}
        {items.length > 0 && (
          <>
            <h4>Content items</h4>
            <div className="cstk-items">{items.map((row) => item(row, false))}</div>
          </>
        )}
        {refused.length > 0 && (
          <>
            <h4>Not moved</h4>
            <div className="cstk-items">{refused.map((row) => item(row, true))}</div>
          </>
        )}
        {!result && count === 0 && <p>Nothing selected can be moved to the recycle bin on {props.targetName}.</p>}
      </>
    );
  }

  const footer = (
    <div className="cstk-dp-footer">
      {result
        ? <Button label="Close" color={ButtonColor.Primary} onClick={close} />
        : (
          <>
            <Button label="Cancel" color={ButtonColor.Secondary} onClick={close} disabled={deleting} />
            <Button
              label={count > 0 ? `Move ${count} to recycle bin` : "Move to recycle bin"}
              color={ButtonColor.Primary}
              destructive
              icon="xp-bin"
              inProgress={deleting}
              disabled={!plan || !!plan.failure || count === 0 || deleting}
              onClick={() => {
                setDeleting(true);
                runDelete();
              }}
            />
          </>
        )}
    </div>
  );

  return (
    <SidePanel
      isVisible
      size={SidePanelSize.Stackable}
      headline={`Move to recycle bin on ${props.targetName}${result ? "" : "?"}`}
      onClose={close}
      footer={footer}
      notificationBar={result ? undefined : (
        <NotificationBarWarning>
          {`Moved items can be restored from the recycle bin on ${props.targetName}. Nothing changes on this instance.`}
        </NotificationBarWarning>
      )}
    >
      <style>{styles}</style>
      <div className="cstk-dp">{body}</div>
    </SidePanel>
  );
};
