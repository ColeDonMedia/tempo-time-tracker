namespace Tempo;

// Columns: English | es | fr | de | pt | it | ja | zh | ko      (English text is the lookup key)
public static partial class Loc
{
    static readonly string[] RowsV =
    {
        // ---- CSV export of invoices ----
        "Export line items|Exportar líneas|Exporter les lignes|Positionen exportieren|Exportar itens|Esporta righe|明細行を書き出す|导出明细行|항목 내보내기",
        "Save these invoices as a spreadsheet file for your accountant|Guarde estas facturas como hoja de cálculo para su contable|Enregistrer ces factures en fichier tableur pour votre comptable|Diese Rechnungen als Tabellendatei für Ihren Steuerberater speichern|Salve estas faturas como planilha para o seu contador|Salva queste fatture come foglio di calcolo per il Suo commercialista|これらの請求書を会計担当者向けにスプレッドシートとして保存します|将这些发票保存为电子表格文件,交给你的会计|이 청구서를 회계사용 스프레드시트 파일로 저장합니다",
        "Save every line of these invoices as a spreadsheet file|Guarde cada línea de estas facturas como hoja de cálculo|Enregistrer chaque ligne de ces factures en fichier tableur|Jede Position dieser Rechnungen als Tabellendatei speichern|Salve cada item destas faturas como planilha|Salva ogni riga di queste fatture come foglio di calcolo|これらの請求書のすべての明細行をスプレッドシートとして保存します|将这些发票的每一行保存为电子表格文件|이 청구서의 모든 항목을 스프레드시트 파일로 저장합니다",
        "There is nothing to export yet.|Todavía no hay nada que exportar.|Il n'y a encore rien à exporter.|Es gibt noch nichts zu exportieren.|Ainda não há nada para exportar.|Non c'è ancora nulla da esportare.|書き出せるものはまだありません。|目前没有可导出的内容。|아직 내보낼 항목이 없습니다.",
        "Exported {0} rows|{0} filas exportadas|{0} lignes exportées|{0} Zeilen exportiert|{0} linhas exportadas|{0} righe esportate|{0} 行を書き出しました|已导出 {0} 行|{0}행을 내보냈습니다",
        // ---- deposits ----
        "DEPOSIT REQUESTED (OPTIONAL)|DEPÓSITO SOLICITADO (OPCIONAL)|ACOMPTE DEMANDÉ (FACULTATIF)|ANZAHLUNG (OPTIONAL)|SINAL SOLICITADO (OPCIONAL)|ACCONTO RICHIESTO (FACOLTATIVO)|手付金(任意)|要求的定金(可选)|선금 요청(선택)",
        "500 or 25%|500 o 25 %|500 ou 25 %|500 oder 25 %|500 ou 25%|500 o 25%|500 または 25%|500 或 25%|500 또는 25%",
        "The deposit should be an amount like 500 or a percent like 25%.|El depósito debe ser un importe como 500 o un porcentaje como 25 %.|L'acompte doit être un montant comme 500 ou un pourcentage comme 25 %.|Die Anzahlung sollte ein Betrag wie 500 oder ein Prozentsatz wie 25 % sein.|O sinal deve ser um valor como 500 ou uma porcentagem como 25%.|L'acconto deve essere un importo come 500 o una percentuale come 25%.|手付金は 500 のような金額、または 25% のような割合で入力してください。|定金应为金额(如 500)或百分比(如 25%)。|선금은 500 같은 금액이나 25% 같은 비율이어야 합니다.",
        "Deposit due now|Depósito a pagar ahora|Acompte à payer maintenant|Jetzt fällige Anzahlung|Sinal a pagar agora|Acconto da pagare ora|今回お支払いの手付金|现应付定金|지금 내야 할 선금",
        "Balance after deposit|Saldo tras el depósito|Solde après l'acompte|Restbetrag nach Anzahlung|Saldo após o sinal|Saldo dopo l'acconto|手付金後の残高|定金后的余额|선금 이후 잔액",
        // ---- automatic late fees ----
        "Apply late fees automatically|Aplicar recargos por mora automáticamente|Appliquer automatiquement les pénalités de retard|Verzugsgebühren automatisch berechnen|Aplicar multas por atraso automaticamente|Applica automaticamente le penali di mora|延滞料を自動で適用する|自动收取滞纳金|연체료 자동 적용",
        "Adds the late fee set below once to each unpaid invoice after its grace period. Undo is offered each time.|Añade el recargo configurado abajo una vez a cada factura impagada tras su periodo de gracia. Siempre se ofrece Deshacer.|Ajoute la pénalité définie ci-dessous une fois à chaque facture impayée après son délai de grâce. Annuler est proposé à chaque fois.|Fügt die unten festgelegte Verzugsgebühr einmal zu jeder unbezahlten Rechnung nach der Karenzzeit hinzu. Rückgängig wird jedes Mal angeboten.|Adiciona a multa definida abaixo uma vez a cada fatura não paga após o período de carência. Desfazer é oferecido a cada vez.|Aggiunge la penale di mora impostata qui sotto una volta a ogni fattura non pagata dopo il periodo di tolleranza. Annulla è proposto ogni volta.|下で設定した延滞料を、猶予期間後の未払い請求書に1回だけ追加します。毎回「元に戻す」を表示します。|在宽限期结束后,向每张未付发票仅添加一次下方设置的滞纳金。每次都可撤销。|유예 기간이 지난 미결제 청구서마다 아래에 설정한 연체료를 한 번만 추가합니다. 매번 실행 취소를 제공합니다.",
        "Set a late fee % below to turn this on.|Defina primero un porcentaje de recargo abajo para activarlo.|Définissez d'abord un pourcentage de pénalité ci-dessous pour l'activer.|Legen Sie unten zuerst einen Verzugsgebühr-Prozentsatz fest, um dies zu aktivieren.|Defina primeiro uma porcentagem de multa abaixo para ativar.|Imposti prima una percentuale di penale qui sotto per attivarlo.|有効にするには、先に下で延滞料(%)を設定してください。|请先在下方设置滞纳金百分比,再启用。|사용하려면 먼저 아래에 연체료(%)를 설정하세요.",
        "Late fees added to {0} invoices|Recargos por mora añadidos a {0} facturas|Pénalités de retard ajoutées à {0} factures|Verzugsgebühren zu {0} Rechnungen hinzugefügt|Multas por atraso adicionadas a {0} faturas|Penali di mora aggiunte a {0} fatture|{0} 件の請求書に延滞料を追加しました|已向 {0} 张发票添加滞纳金|청구서 {0}건에 연체료를 추가했습니다",
        "Late fee removed|Recargo eliminado|Pénalité supprimée|Verzugsgebühr entfernt|Multa removida|Penale rimossa|延滞料を削除しました|已移除滞纳金|연체료를 삭제했습니다",
        // ---- e-invoice (UBL XML) ----
        "Export e-invoice (UBL XML)|Exportar factura electrónica (UBL XML)|Exporter la facture électronique (UBL XML)|E-Rechnung exportieren (UBL-XML)|Exportar fatura eletrônica (UBL XML)|Esporta fattura elettronica (UBL XML)|電子インボイスを書き出す(UBL XML)|导出电子发票(UBL XML)|전자 청구서 내보내기(UBL XML)",
        "E-invoice XML saved|XML de la factura electrónica guardado|XML de la facture électronique enregistré|E-Rechnungs-XML gespeichert|XML da fatura eletrônica salvo|XML della fattura elettronica salvato|電子インボイスの XML を保存しました|电子发票 XML 已保存|전자 청구서 XML을 저장했습니다",
        "A quote can't be sent as an e-invoice. Convert it to an invoice first.|Un presupuesto no se puede enviar como factura electrónica. Conviértalo primero en factura.|Un devis ne peut pas être envoyé comme facture électronique. Convertissez-le d'abord en facture.|Ein Angebot kann nicht als E-Rechnung gesendet werden. Wandeln Sie es zuerst in eine Rechnung um.|Um orçamento não pode ser enviado como fatura eletrônica. Converta-o primeiro em fatura.|Un preventivo non può essere inviato come fattura elettronica. Lo converta prima in fattura.|見積書は電子インボイスとして送れません。先に請求書に変換してください。|报价单不能作为电子发票发送。请先转换为发票。|견적서는 전자 청구서로 보낼 수 없습니다. 먼저 청구서로 변환하세요.",
        // ---- app rules (passive tracking) ----
        "App rules|Reglas de aplicaciones|Règles d'applications|App-Regeln|Regras de aplicativos|Regole delle app|アプリのルール|应用规则|앱 규칙",
        "App rules only work while \"Track which app I'm using, to suggest entries I forgot\" is on. Tempo only offers to start the timer: it never starts one by itself.|Las reglas solo funcionan mientras «Registrar qué aplicación uso para sugerir registros olvidados» esté activado. Tempo solo ofrece iniciar el temporizador: nunca lo inicia por sí solo.|Les règles ne fonctionnent que lorsque « Suivre l'application utilisée pour suggérer les entrées oubliées » est activé. Tempo propose seulement de démarrer le minuteur : il n'en démarre jamais un tout seul.|Die Regeln funktionieren nur, solange „Erfassen, welche App ich nutze, um vergessene Einträge vorzuschlagen“ eingeschaltet ist. Tempo bietet nur an, den Timer zu starten, und startet nie selbst einen.|As regras só funcionam enquanto “Acompanhar qual app estou usando para sugerir registros esquecidos” estiver ativado. O Tempo só oferece iniciar o cronômetro: nunca inicia um sozinho.|Le regole funzionano solo mentre «Registra quale app sto usando per suggerire voci dimenticate» è attivo. Tempo si limita a proporre di avviare il timer: non ne avvia mai uno da solo.|ルールは「使っているアプリを記録して、記録し忘れた時間を提案する」がオンの間だけ動作します。Tempo はタイマーの開始を提案するだけで、自動では開始しません。|只有开启“记录我正在使用的应用,以建议忘记记录的时间”时规则才会生效。Tempo 只会提示是否开始计时,绝不会自动开始。|규칙은 “사용 중인 앱을 기록해 잊은 항목 제안하기” 설정이 켜져 있을 때만 작동합니다. Tempo는 타이머 시작을 제안만 하며 자동으로 시작하지 않습니다.",
        "{0} for {1} min: offer {2}|{0} durante {1} min: ofrecer {2}|{0} pendant {1} min : proposer {2}|{0} für {1} Min.: {2} anbieten|{0} por {1} min: oferecer {2}|{0} per {1} min: proponi {2}|{0} を {1} 分使用: {2} を提案|{0} 持续 {1} 分钟:提示 {2}|{0} {1}분: {2} 제안",
        "(project removed)|(proyecto eliminado)|(projet supprimé)|(Projekt entfernt)|(projeto removido)|(progetto rimosso)|(プロジェクト削除済み)|(项目已删除)|(프로젝트 삭제됨)",
        "Remove rule|Quitar regla|Supprimer la règle|Regel entfernen|Remover regra|Rimuovi regola|ルールを削除|删除规则|규칙 삭제",
        "Rule removed|Regla eliminada|Règle supprimée|Regel entfernt|Regra removida|Regola rimossa|ルールを削除しました|规则已删除|규칙을 삭제했습니다",
        "e.g. figma|p. ej. figma|p. ex. figma|z. B. figma|ex.: figma|es. figma|例: figma|例如 figma|예: figma",
        "optional|opcional|facultatif|optional|opcional|facoltativo|任意|可选|선택",
        "APP (PROCESS NAME)|APLICACIÓN (NOMBRE DEL PROCESO)|APPLICATION (NOM DU PROCESSUS)|APP (PROZESSNAME)|APLICATIVO (NOME DO PROCESSO)|APP (NOME DEL PROCESSO)|アプリ(プロセス名)|应用(进程名)|앱(프로세스 이름)",
        "TITLE CONTAINS|EL TÍTULO CONTIENE|LE TITRE CONTIENT|TITEL ENTHÄLT|O TÍTULO CONTÉM|IL TITOLO CONTIENE|タイトルに含む|标题包含|제목 포함",
        "MINUTES IN FRONT|MINUTOS AL FRENTE|MINUTES AU PREMIER PLAN|MINUTEN IM VORDERGRUND|MINUTOS EM PRIMEIRO PLANO|MINUTI IN PRIMO PIANO|前面にある分数|前台分钟数|전면 사용 시간(분)",
        "OFFER THIS PROJECT|PROPONER ESTE PROYECTO|PROPOSER CE PROJET|DIESES PROJEKT ANBIETEN|OFERECER ESTE PROJETO|PROPONI QUESTO PROGETTO|提案するプロジェクト|提示此项目|제안할 프로젝트",
        "Add rule|Añadir regla|Ajouter la règle|Regel hinzufügen|Adicionar regra|Aggiungi regola|ルールを追加|添加规则|규칙 추가",
        "Enter an app name and pick a project.|Introduzca el nombre de una aplicación y elija un proyecto.|Saisissez un nom d'application et choisissez un projet.|Geben Sie einen App-Namen ein und wählen Sie ein Projekt.|Digite o nome de um aplicativo e escolha um projeto.|Inserisca il nome di un'app e scelga un progetto.|アプリ名を入力し、プロジェクトを選んでください。|请输入应用名称并选择项目。|앱 이름을 입력하고 프로젝트를 선택하세요.",
        "Minutes should be between 1 and 480.|Los minutos deben estar entre 1 y 480.|Les minutes doivent être comprises entre 1 et 480.|Die Minuten müssen zwischen 1 und 480 liegen.|Os minutos devem estar entre 1 e 480.|I minuti devono essere tra 1 e 480.|分は 1〜480 で指定してください。|分钟数应在 1 到 480 之间。|분은 1에서 480 사이여야 합니다.",
        "You've had {0} open for {1} minutes. Start the timer on {2}?|Lleva {1} minutos con {0} abierto. ¿Iniciar el temporizador en {2}?|Vous avez {0} ouvert depuis {1} minutes. Démarrer le minuteur sur {2} ?|{0} ist seit {1} Minuten geöffnet. Timer für {2} starten?|Você está com {0} aberto há {1} minutos. Iniciar o cronômetro em {2}?|Ha {0} aperto da {1} minuti. Avviare il timer su {2}?|{0} を {1} 分間使っています。{2} のタイマーを開始しますか?|你已使用 {0} {1} 分钟。要为 {2} 开始计时吗?|{0} 앱을 {1}분 동안 사용했습니다. {2} 프로젝트의 타이머를 시작할까요?",
        "No rules yet.|Aún no hay reglas.|Aucune règle pour l'instant.|Noch keine Regeln.|Ainda não há regras.|Ancora nessuna regola.|ルールはまだありません。|还没有规则。|아직 규칙이 없습니다.",
        "CSV file|Archivo CSV|Fichier CSV|CSV-Datei|Arquivo CSV|File CSV|CSV ファイル|CSV 文件|CSV 파일",
        "Mini timer (Ctrl+M)|Minitemporizador (Ctrl+M)|Mini-minuteur (Ctrl+M)|Mini-Timer (Strg+M)|Minicronômetro (Ctrl+M)|Mini timer (Ctrl+M)|ミニタイマー (Ctrl+M)|迷你计时器 (Ctrl+M)|미니 타이머 (Ctrl+M)",
        "e.g. Monthly retainer|p. ej. Iguala mensual|ex. Forfait mensuel|z. B. Monatspauschale|ex.: Retainer mensal|es. Canone mensile|例: 月額リテイナー|例如:月度服务费|예: 월 정액 계약",
        "Thank you for your business.|Gracias por su confianza.|Merci pour votre confiance.|Vielen Dank für Ihren Auftrag.|Obrigado pela sua confiança.|Grazie per la fiducia accordata.|ご利用いただき、ありがとうございます。|感谢您的惠顾。|이용해 주셔서 감사합니다.",
        "1:30 or 1.5|1:30 o 1,5|1:30 ou 1,5|1:30 oder 1,5|1:30 ou 1,5|1:30 o 1,5|1:30 または 1.5|1:30 或 1.5|1:30 또는 1.5",
        "Images|Imágenes|Images|Bilder|Imagens|Immagini|画像|图片|이미지",
        "Tempo backup|Copia de seguridad de Tempo|Sauvegarde Tempo|Tempo-Sicherung|Backup do Tempo|Backup di Tempo|Tempo バックアップ|Tempo 备份|Tempo 백업",
        "Tempo data|Datos de Tempo|Données Tempo|Tempo-Daten|Dados do Tempo|Dati di Tempo|Tempo データ|Tempo 数据|Tempo 데이터",
        "Receipts|Recibos|Reçus|Belege|Recibos|Ricevute|領収書|收据|영수증",
        "Blue|Azul|Bleu|Blau|Azul|Blu|ブルー|蓝色|파랑",
        "Mint|Menta|Menthe|Mint|Menta|Menta|ミント|薄荷绿|민트",
        "Teal|Verde azulado|Sarcelle|Petrol|Verde-azulado|Verde acqua|ティール|青绿色|청록",
        "Violet|Violeta|Violet|Violett|Violeta|Viola|バイオレット|紫罗兰|보라",
        "Coral|Coral|Corail|Koralle|Coral|Corallo|コーラル|珊瑚色|코랄",
        "Gold|Dorado|Or|Gold|Dourado|Oro|ゴールド|金色|골드",
        "Rose|Rosa|Rose|Rosé|Rosa|Rosa|ローズ|玫瑰色|로즈",
    };
}
