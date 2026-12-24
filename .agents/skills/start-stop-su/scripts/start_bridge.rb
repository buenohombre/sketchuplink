module SketchupLinkStartup
  MAX_ATTEMPTS = 50 # 50 * 0.2s = 10 seconds

  def self.try_run
    return false unless defined?(SketchupLink)

    if SketchupLink.respond_to?(:start_bridge)
      SketchupLink.start_bridge
    end

    if ENV['SKETCHUP_LINK_OPEN_PANEL_CONTAINERS'] == '1' &&
       SketchupLink.respond_to?(:show_panel_containers_page)
      SketchupLink.show_panel_containers_page
    end

    true
  rescue StandardError => error
    puts "SketchUp Link startup failed: #{error.class}: #{error.message}"
    true
  end

  def self.run_when_ready
    return if try_run

    attempts = 0
    timer_id = nil
    timer_id = UI.start_timer(0.2, true) do
      attempts += 1
      if try_run || attempts >= MAX_ATTEMPTS
        UI.stop_timer(timer_id) if timer_id
      end
    end
  end

  if ENV['SKETCHUP_LINK_NEW_FROM_TEMPLATE'] == '1'
    UI.start_timer(0.1, false) do
      Sketchup.file_new
      run_when_ready
    end
  else
    run_when_ready
  end
end
