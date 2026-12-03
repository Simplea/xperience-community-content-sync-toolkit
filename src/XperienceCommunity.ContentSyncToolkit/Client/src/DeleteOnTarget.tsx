import { useState } from "react";

import { ActionComponentProps, usePageCommand } from "@kentico/xperience-admin-base";
import { Dialog } from "@kentico/xperience-admin-components";

/** One row of the dialog (DeleteOnTargetDialogRow). */
interface DialogRow {
  readonly rowId: string;
  readonly name: string;
  readonly state: "goes" | "withParent" | "refused";
  readonly reason: string | null;
  readonly notes: string[];
  readonly childPages: string[];
}

/** What the page answers before anything is deleted (DeleteOnTargetDialogPlan). */
interface Plan {
  readonly rows: DialogRow[];
  readonly count: number;
  readonly failure: string | null;
}

/** What the page answers after deleting (DeleteOnTargetDialogResult). */
interface Result {
  readonly succeeded: boolean;
  readonly message: string;
  readonly rows: DialogRow[];
}

/** What the server configures (DeleteOnTargetClientProperties), next to Kentico's action props. */
interface DeleteOnTargetProps extends ActionComponentProps<{ readonly selectedIdentifiers: string | string[] }> {
  readonly targetName: string;
}

const colors = { ink: "#151515", muted: "#6b6470", line: "#e7e1e4", red: "#c4001a", green: "#0b7a6c" };

const styles = `
.cstk-del { font-size: 14px; color: ${colors.ink}; line-height: 1.45; }
.cstk-del p { margin: 0 0 12px; }
.cstk-del h4 { margin: 16px 0 6px; font-size: 13px; font-weight: 600; color: ${colors.muted}; text-transform: uppercase; letter-spacing: .04em; }
.cstk-del ul { list-style: none; margin: 0; padding: 0; border-top: 1px solid ${colors.line}; }
.cstk-del li { padding: 8px 0; border-bottom: 1px solid ${colors.line}; }
.cstk-del .cstk-name { font-weight: 600; word-break: break-all; }
.cstk-del .cstk-note { color: ${colors.muted}; font-size: 13px; }
.cstk-del .cstk-children { color: ${colors.muted}; font-size: 13px; margin-top: 2px; }
.cstk-del .cstk-refused .cstk-name { color: ${colors.muted}; font-weight: 400; }
.cstk-del .cstk-reason { color: ${colors.red}; font-size: 13px; }
.cstk-del .cstk-failure { color: ${colors.red}; }
.cstk-del .cstk-done { color: ${colors.green}; font-weight: 600; }
`;

const identifiersOf = (selected: string | string[] | undefined) =>
  selected === undefined ? [] : Array.isArray(selected) ? [...selected] : [selected];

const Row = ({ row }: { row: DialogRow }) => (
  <li className={row.state === "refused" ? "cstk-refused" : undefined}>
    <div className="cstk-name">{row.name}</div>
    {row.reason && <div className="cstk-reason">{row.reason}</div>}
    {row.notes.map((note) => <div key={note} className="cstk-note">{note}</div>)}
    {row.childPages.length > 0 && (
      <div className="cstk-children">
        With {row.childPages.length} child page{row.childPages.length === 1 ? "" : "s"}: {row.childPages.join(", ")}
      </div>
    )}
  </li>
);

const Rows = ({ title, rows }: { title: string; rows: DialogRow[] }) =>
  rows.length === 0 ? null : (
    <>
      <h4>{title}</h4>
      <ul>{rows.map((row) => <Row key={row.rowId} row={row} />)}</ul>
    </>
  );

/**
 * Delete on target: lists what deleting the selected rows on the target would do, as the target and this
 * instance work it out, and deletes only when the editor confirms. Everything goes to the target's
 * recycle bin. See docs/specs/delete-on-target.md.
 */
export const DeleteOnTargetComponent = (props: DeleteOnTargetProps) => {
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

  const remove = () => {
    setDeleting(true);
    runDelete();
  };

  const shown = result?.rows ?? plan?.rows ?? [];
  const going = shown.filter((row) => row.state === "goes");
  const withParent = shown.filter((row) => row.state === "withParent");
  const refused = shown.filter((row) => row.state === "refused");
  const count = plan?.count ?? 0;
  const canDelete = !result && plan !== null && !plan.failure && count > 0;

  let body;
  if (!plan) {
    body = <p>Checking with {props.targetName}…</p>;
  } else if (plan.failure) {
    body = <p className="cstk-failure">{plan.failure}</p>;
  } else {
    body = (
      <>
        {result
          ? <p className={result.succeeded ? "cstk-done" : "cstk-failure"}>{result.message}</p>
          : (
            <p>
              {count > 0
                ? `Moved items can be restored from the recycle bin on ${props.targetName}. Nothing changes on this instance.`
                : `Nothing selected can be moved to the recycle bin on ${props.targetName}.`}
            </p>
          )}
        <Rows title={result ? "Moved" : "Selected"} rows={going} />
        <Rows title={result ? "Moved with their parent page" : "Child pages of selected pages"} rows={withParent} />
        <Rows title="Not moved" rows={refused} />
      </>
    );
  }

  return (
    <Dialog
      isOpen
      headline={`Move to recycle bin on ${props.targetName}${result ? "" : "?"}`}
      headerCloseButton={{ tooltipText: "Close" }}
      isDismissable={!deleting}
      onClose={close}
      minWidth={560}
      actionInProgress={deleting}
      confirmAction={
        result
          ? { label: "Close", onClick: close }
          : {
            label: count > 0 ? `Move ${count} to recycle bin` : "Move to recycle bin",
            destructive: true,
            disabled: !canDelete || deleting,
            inProgress: deleting,
            onClick: remove,
          }
      }
      // After deleting, Close is the only action left.
      cancelAction={{ label: result ? "" : "Cancel", onClick: close, disabled: deleting }}
    >
      <style>{styles}</style>
      <div className="cstk-del">{body}</div>
    </Dialog>
  );
};
