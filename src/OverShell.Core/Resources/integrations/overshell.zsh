# Source at the end of .zshrc. Share the user's hooks and line editor.
if [[ -o interactive && -n ${OVERSHELL_TAB_ID-} && -z ${__overshell_marks-} ]]; then
    typeset -g __overshell_marks=ready
    autoload -Uz add-zsh-hook
    __overshell_preexec() { __overshell_marks=running; printf '\033]133;C\007'; }
    __overshell_precmd() {
        local code=$?
        if [[ $__overshell_marks == running ]]; then printf '\033]133;D;%d\007' "$code"; fi
        __overshell_marks=ready
        printf '\033]133;A\007'
        # Keep B attached to the prompt itself. ZLE can discard output from a
        # line-init widget when another widget or theme redraws the line.
        local end=$'%{\033]133;B\007%}'
        if [[ $PROMPT != *"$end" ]]; then PROMPT+="$end"; fi
    }
    add-zsh-hook preexec __overshell_preexec
    add-zsh-hook precmd __overshell_precmd
fi
